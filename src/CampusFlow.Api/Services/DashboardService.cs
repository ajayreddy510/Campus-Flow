using CampusFlow.Api.Core;
using CampusFlow.Api.Models;
using CampusFlow.Api.Repositories;
using CampusFlow.Shared;

namespace CampusFlow.Api.Services;

public class DashboardService(UserRepository users, DriveRepository driveRepo, DriveRegistrationRepository registrations, AnalyticsRepository analytics, PlacementDriveService drives, AssessmentService assessments, SchedulingService scheduling, OfferService offerService)
{
    public async Task<StudentDashboardDto> StudentAsync(int studentId)
    {
        var s = await users.FindStudentAsync(studentId) ?? throw ApiException.NotFound("Profile");
        var all = await drives.ListForStudentAsync(studentId);
        var applications = await drives.ApplicationsAsync(studentId);
        var tests = await assessments.ListForStudentAsync(studentId);
        var now = DateTime.UtcNow;

        var open = all.Where(d => d.AcceptingRegistrations && d.Eligible == true).ToList();
        var waiting = open.Where(d => !d.Declined && d.MyStatus is null or RegistrationStatus.Withdrawn).OrderBy(d => d.RegistrationDeadline).ToList();
        var active = applications.Where(a => a.Registration.Status is RegistrationStatus.Registered or RegistrationStatus.InProgress && a.DriveStatus is not (DriveStatus.Cancelled or DriveStatus.Completed)).ToList();

        // A stage with times to choose from has no date for this student yet.
        var toBook = await scheduling.ToBookAsync(active, studentId);
        var toAnswer = (await offerService.MineAsync(studentId)).Where(o => o.Offer.Status == OfferStatus.Offered && o.Offer.Terms.RespondBy > now).ToList();
        var upcoming = active.SelectMany(a => a.Stages.Where(x => x.ScheduledAt > now && !toBook.Any(b => b.DriveId == a.DriveId && b.StageName == x.Name) && x.Order >= (a.Stages.FirstOrDefault(c => c.Id == a.Registration.CurrentStageId)?.Order ?? 0))
                .Select(x => new UpcomingEventDto(x.ScheduledAt!.Value, x.Name, a.CompanyName, $"/drives/{a.DriveId}")))
            .Concat(tests.Where(t => t.ClosesAt > now && (t.CanStart || t.OpensAt > now)).Select(t => new UpcomingEventDto(t.ClosesAt!.Value, $"{t.Title} closes", t.DriveName ?? "Assessment", "/assessments")))
            .Concat(toAnswer.Select(o => new UpcomingEventDto(o.Offer.Terms.RespondBy!.Value, "Offer reply due", o.CompanyName, "/offers")))
            .OrderBy(e => e.At).Take(6).ToList();

        return new(s.User.FullName, s.Department, s.Cgpa, applications.Any(a => a.Registration.HoldsOffer),
            open.Count, waiting.Count, active.Count, applications.Count(a => a.Registration.HoldsOffer),
            waiting.Take(4).ToList(), applications.Where(a => a.Registration.Status != RegistrationStatus.Withdrawn).Take(4).ToList(), tests.Where(t => t.CanStart).Take(4).ToList(), upcoming, toBook,
            toAnswer.Select(o => new OfferToAnswerDto(o.DriveId, o.CompanyName, o.Offer.Terms.RespondBy!.Value)).ToList());
    }

    public async Task<AnalyticsDto> AnalyticsAsync(int? year)
    {
        var totals = await analytics.StudentsByDepartmentAsync(year);
        var placed = await analytics.PlacedByDepartmentAsync(year);
        var offers = await analytics.OffersAsync(year);
        var status = await analytics.RegistrationsByStatusAsync(year);
        var selected = await analytics.SelectedByDriveAsync();
        var list = await driveRepo.ListAsync(includeDrafts: false);
        var packages = offers.Where(o => o.PackageLpa != null).Select(o => o.PackageLpa!.Value).ToList();

        var progress = new List<DriveProgressDto>();
        foreach (var d in list.Where(d => d.Status is DriveStatus.Open or DriveStatus.Closed).OrderBy(d => d.Status).ThenBy(d => d.RegistrationDeadline).Take(8))
        {
            var a = await drives.AssuranceAsync(d.Id);
            progress.Add(new(d.Id, d.DisplayName, d.Status, d.RegistrationDeadline, a.Eligible, a.Registered + a.Declined, await registrations.CountAsync(d.Id), selected.GetValueOrDefault(d.Id)));
        }
        RegistrationStatus[] order = [RegistrationStatus.Registered, RegistrationStatus.InProgress, RegistrationStatus.Selected, RegistrationStatus.Rejected];
        return new(totals.Values.Sum(), await analytics.ActivatedAsync(year), placed.Values.Sum(), list.Count(d => d.IsAccepting(DateTime.UtcNow)), list.Count,
            status.Where(s => s.Key != RegistrationStatus.Withdrawn).Sum(s => s.Value), offers.Count, offers.Count(o => o.Accepted),
            packages.Count == 0 ? null : Math.Round(packages.Average(), 1), packages.Count == 0 ? null : packages.Max(),
            totals.OrderBy(t => t.Key).Select(t => new DepartmentPlacementDto(t.Key, t.Value, placed.GetValueOrDefault(t.Key))).ToList(),
            order.Select(o => new LabelValue(o.ToString(), status.GetValueOrDefault(o))).ToList(),
            progress, await analytics.AssessmentParticipationAsync(year), await analytics.GraduationYearsAsync());
    }
}
