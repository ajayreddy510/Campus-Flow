using CampusFlow.Api.Core;
using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Api.Repositories;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Services;

public class PlacementDriveService(
    AppDbContext db, DriveRepository drives, DriveRegistrationRepository registrations, UserRepository users, InterviewSlotRepository slots, OfferRepository offerRepo,
    NotificationService notifications, AppOptions options)
{
    // ---------- Browsing ----------

    public async Task<List<DriveSummaryDto>> ListForStaffAsync()
    {
        var counts = await registrations.CountsAsync();
        return (await drives.ListAsync(includeDrafts: true)).Select(d => Summary(d, counts.GetValueOrDefault(d.Id))).ToList();
    }

    public async Task<List<DriveSummaryDto>> ListForStudentAsync(int studentId)
    {
        var student = await RequireStudentAsync(studentId);
        var all = await registrations.ForStudentAsync(studentId);
        var mine = all.ToDictionary(r => r.DriveId, r => r.Status);
        var responses = (await drives.ResponsesForStudentAsync(studentId)).ToDictionary(r => r.DriveId);
        var (held, policy) = ((await users.OffersHeldAsync(studentId))[studentId].ToList(), await users.PolicyAsync());
        return (await drives.ListAsync(includeDrafts: false)).Select(d => Summary(d, 0) with
        {
            Eligible = EligibilityEvaluator.Evaluate(d, student, OfferStanding.For(held, d.Id, policy)).Eligible,
            MyStatus = mine.TryGetValue(d.Id, out var s) ? s : null,
            Declined = responses.TryGetValue(d.Id, out var r) && r.DeclinedAt != null
        }).ToList();
    }

    public async Task<DriveDetailDto> GetForStaffAsync(int id)
    {
        var d = await RequireAsync(id);
        return Detail(d, await registrations.CountAsync(id), null, null, false);
    }

    public async Task<DriveDetailDto> GetForStudentAsync(int id, int studentId)
    {
        var d = await RequireAsync(id);
        if (d.Status == DriveStatus.Draft) throw ApiException.NotFound("Drive");
        var student = await RequireStudentAsync(studentId);
        var response = await RecordViewAsync(id, studentId);
        var mine = await registrations.FindAsync(id, studentId);
        var eligibility = EligibilityEvaluator.Evaluate(d, student, await StandingAsync(studentId, id));
        var booked = await BookedTimesAsync(studentId);
        var detail = Detail(d, 0, eligibility, mine == null ? null : Mine(mine), response.DeclinedAt != null);
        return detail with { Stages = WithTimes(detail.Stages, booked) };
    }

    public async Task<List<MyApplicationDto>> ApplicationsAsync(int studentId)
    {
        var booked = await BookedTimesAsync(studentId);
        return (await registrations.ForStudentAsync(studentId))
            .Select(r => new MyApplicationDto(r.DriveId, r.Drive.CompanyName, r.Drive.RoleTitle, r.Drive.PackageLpa, r.Drive.Status, WithTimes(Stages(r.Drive), booked), Mine(r))).ToList();
    }

    private async Task<Dictionary<int, DateTime>> BookedTimesAsync(int studentId) => (await slots.ForStudentAsync(studentId)).ToDictionary(s => s.StageId, s => s.StartsAt);

    /// <summary>A student's own interview time replaces the stage's general date.</summary>
    private static List<StageDto> WithTimes(List<StageDto> stages, Dictionary<int, DateTime> booked) =>
        stages.Select(s => booked.TryGetValue(s.Id, out var at) ? s with { ScheduledAt = at } : s).ToList();

    // ---------- Student actions ----------

    public async Task RegisterAsync(int id, int studentId)
    {
        var d = await RequireAsync(id);
        if (d.Status == DriveStatus.Draft) throw ApiException.NotFound("Drive");
        if (!d.IsAccepting(DateTime.UtcNow)) throw ApiException.Conflict("Registration for this drive has closed.");
        var student = await RequireStudentAsync(studentId);
        var check = EligibilityEvaluator.Evaluate(d, student, await StandingAsync(studentId, id));
        if (!check.Eligible)
            throw ApiException.Forbidden("You do not meet the criteria: " + string.Join(", ", check.Checks.Where(c => !c.Passed).Select(c => c.Label.ToLowerInvariant())) + ".");

        var existing = await registrations.FindAsync(id, studentId);
        if (existing is { Status: not RegistrationStatus.Withdrawn }) throw ApiException.Conflict("You are already registered for this drive.");
        if (existing != null) (existing.Status, existing.RegisteredAt, existing.CurrentStageId, existing.CurrentOutcome) = (RegistrationStatus.Registered, DateTime.UtcNow, null, null);
        else registrations.Add(new DriveRegistration { DriveId = id, StudentId = studentId, Status = RegistrationStatus.Registered });

        var response = await RecordViewAsync(id, studentId, save: false);
        (response.DeclinedAt, response.DeclineReason) = (null, null);
        await db.SaveChangesAsync();
        await notifications.NotifyAsync([studentId], $"Registered: {d.DisplayName}", "Your registration is confirmed. You will hear from us at every stage.", NotificationType.Drive, $"/drives/{id}", push: false);
    }

    public async Task WithdrawAsync(int id, int studentId)
    {
        var d = await RequireAsync(id);
        var r = await registrations.FindAsync(id, studentId) ?? throw ApiException.NotFound("Registration");
        if (r.Status != RegistrationStatus.Registered || !d.IsAccepting(DateTime.UtcNow))
            throw ApiException.Conflict("Selection has started or registration has closed. Contact the placement office to withdraw.");
        r.Status = RegistrationStatus.Withdrawn;
        await db.SaveChangesAsync();
    }

    public async Task DeclineAsync(int id, int studentId, string? reason)
    {
        var d = await RequireAsync(id);
        if (!d.IsAccepting(DateTime.UtcNow)) throw ApiException.Conflict("Registration for this drive has closed.");
        if (await registrations.FindAsync(id, studentId) is { Status: not RegistrationStatus.Withdrawn })
            throw ApiException.Conflict("You are registered for this drive. Withdraw first.");
        var response = await RecordViewAsync(id, studentId, save: false);
        (response.DeclinedAt, response.DeclineReason) = (DateTime.UtcNow, string.IsNullOrWhiteSpace(reason) ? null : reason.Trim());
        await db.SaveChangesAsync();
    }

    // ---------- Officer actions ----------

    public async Task<int> CreateAsync(DriveForm form, int officerId)
    {
        var d = new PlacementDrive { CreatedById = officerId, Status = DriveStatus.Draft };
        Apply(d, form);
        d.Stages = form.Stages.Select((s, i) => new DriveStage { Order = i + 1, Name = s.Name.Trim(), ScheduledAt = s.ScheduledAt, Instructions = s.Instructions }).ToList();
        db.Drives.Add(d);
        await db.SaveChangesAsync();
        return d.Id;
    }

    public async Task UpdateAsync(int id, DriveForm form)
    {
        var d = await RequireAsync(id);
        if (d.Status is DriveStatus.Completed or DriveStatus.Cancelled) throw ApiException.Conflict("A finished drive cannot be edited.");
        if (d.Status == DriveStatus.Open && form.RegistrationDeadline <= DateTime.UtcNow) throw ApiException.BadRequest("Set a future deadline, or close the drive instead.");
        if (form.RegistrationDeadline != d.RegistrationDeadline) d.AutoReminderSent = false;
        Apply(d, form);

        var keep = form.Stages.Where(s => s.Id != null).Select(s => s.Id!.Value).ToHashSet();
        if (keep.Any(k => d.Stages.All(s => s.Id != k))) throw ApiException.BadRequest("A stage no longer exists. Reload the page.");
        foreach (var removed in d.Stages.Where(s => !keep.Contains(s.Id)).ToList())
        {
            if (await slots.StageHasSlotsAsync(removed.Id)) throw ApiException.Conflict($"\"{removed.Name}\" has interview times. Delete them before removing the stage.");
            if (await registrations.StageInUseAsync(removed.Id)) throw ApiException.Conflict($"Candidates are at \"{removed.Name}\", so it cannot be removed.");
            d.Stages.Remove(removed);
        }
        for (var i = 0; i < form.Stages.Count; i++)
        {
            var f = form.Stages[i];
            var stage = d.Stages.FirstOrDefault(s => f.Id != null && s.Id == f.Id);
            if (stage == null) d.Stages.Add(stage = new DriveStage());
            (stage.Order, stage.Name, stage.ScheduledAt, stage.Instructions) = (i + 1, f.Name.Trim(), f.ScheduledAt, f.Instructions);
        }
        await db.SaveChangesAsync();
    }

    public async Task ChangeStatusAsync(int id, DriveStatus next)
    {
        var d = await RequireAsync(id);
        DriveStatus[] allowed = d.Status switch
        {
            DriveStatus.Draft => [DriveStatus.Open],
            DriveStatus.Open => [DriveStatus.Closed, DriveStatus.Cancelled],
            DriveStatus.Closed => [DriveStatus.Open, DriveStatus.Completed, DriveStatus.Cancelled],
            _ => []
        };
        if (!allowed.Contains(next)) throw ApiException.Conflict($"A {d.Status.ToString().ToLower()} drive cannot be changed to {next.ToString().ToLower()}.");
        if (next == DriveStatus.Open)
        {
            if (d.RegistrationDeadline <= DateTime.UtcNow) throw ApiException.BadRequest("Set a future registration deadline before opening the drive.");
            if (d.Stages.Count == 0) throw ApiException.BadRequest("Add at least one selection stage before opening the drive.");
        }
        if (next == DriveStatus.Cancelled && await offerRepo.AnyLiveAsync(id)) throw ApiException.Conflict("Students hold offers from this drive. Withdraw them before cancelling it.");
        var firstPublish = next == DriveStatus.Open && d.PublishedAt == null;
        d.Status = next;
        if (firstPublish) d.PublishedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();

        if (firstPublish)
        {
            var eligible = await EligibleStudentsAsync(d);
            await notifications.NotifyAsync(eligible.Select(s => s.UserId), $"New drive: {d.DisplayName}",
                $"You meet the eligibility criteria. Register before {options.FormatLocal(d.RegistrationDeadline)}.", NotificationType.Drive, $"/drives/{id}");
        }
        else if (next == DriveStatus.Cancelled)
        {
            var affected = (await registrations.ForDriveAsync(id)).Where(r => r.Status is not RegistrationStatus.Withdrawn).Select(r => r.StudentId);
            await notifications.NotifyAsync(affected, $"Cancelled: {d.DisplayName}", "The company or placement office has cancelled this drive.", NotificationType.Drive, $"/drives/{id}");
        }
    }

    public async Task DeleteAsync(int id)
    {
        var d = await RequireAsync(id);
        if (d.Status != DriveStatus.Draft) throw ApiException.Conflict("Only drafts can be deleted. Cancel a published drive instead.");
        db.Drives.Remove(d);
        await db.SaveChangesAsync();
    }

    public async Task<List<CandidateDto>> CandidatesAsync(int id)
    {
        await RequireAsync(id);
        var withFile = (await db.Resumes.Where(f => db.Registrations.Any(r => r.DriveId == id && r.StudentId == f.StudentId)).Select(f => f.StudentId).ToListAsync()).ToHashSet();
        return (await registrations.ForDriveAsync(id)).Select(r => new CandidateDto(
            r.Id, r.StudentId, r.Student.User.FullName, r.Student.User.Email, r.Student.RollNumber, r.Student.Department, r.Student.GraduationYear,
            r.Student.Cgpa, r.Student.ResumeUrl, r.Status, r.CurrentStageId, r.CurrentStage?.Name, r.CurrentOutcome, r.RegisteredAt, withFile.Contains(r.StudentId))).ToList();
    }

    public async Task<byte[]> ExportCandidatesAsync(int id) => TabularFile.ToXlsx("Candidates",
        ["Roll number", "Name", "Email", "Department", "Graduation year", "CGPA", "Status", "Stage", "Outcome", "Resume", "Registered at"],
        (await CandidatesAsync(id)).Select(c => new object?[]
        {
            c.RollNumber, c.FullName, c.Email, c.Department, c.GraduationYear, c.Cgpa, c.Status.ToString(), c.CurrentStageName ?? "", c.CurrentOutcome?.ToString() ?? "",
            c.HasResumeFile ? "Uploaded" : c.ResumeUrl ?? "", options.FormatLocal(c.RegisteredAt)
        }));

    public async Task<int> UpdateStageAsync(int id, StageUpdateRequest req, int officerId)
    {
        var d = await RequireAsync(id);
        var stage = d.Stages.FirstOrDefault(s => s.Id == req.StageId) ?? throw ApiException.NotFound("Stage");
        var selected = (await registrations.ForDriveAsync(id)).Where(r => req.RegistrationIds.Contains(r.Id) && r.Status != RegistrationStatus.Withdrawn).ToList();
        if (selected.Count == 0) throw ApiException.BadRequest("Select at least one active candidate.");
        if (selected.FirstOrDefault(r => r.Offer is { IsLive: true }) is { } held) throw ApiException.Conflict($"{held.Student.User.FullName} has an offer. Withdraw it before changing their result.");
        foreach (var r in selected) RecordStage(r, stage, req.Outcome, req.Note, officerId);
        await db.SaveChangesAsync();
        await slots.ReleaseStaleAsync(id, DateTime.UtcNow);
        if (req.Notify) await NotifyStageAsync(d, stage, selected.Select(r => (r.StudentId, req.Outcome, req.Note)));
        return selected.Count;
    }

    /// <summary>Applies one stage result. Shared by manual updates and file imports.</summary>
    public static void RecordStage(DriveRegistration r, DriveStage stage, StageOutcome outcome, string? note, int officerId)
    {
        r.CurrentStageId = stage.Id;
        r.CurrentStage = stage;
        r.CurrentOutcome = outcome;
        r.Status = outcome switch
        {
            StageOutcome.Selected => RegistrationStatus.Selected,
            StageOutcome.Rejected or StageOutcome.Absent => RegistrationStatus.Rejected,
            _ => RegistrationStatus.InProgress
        };
        r.History.Add(new StageEvent { StageName = stage.Name, Outcome = outcome, Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(), RecordedById = officerId });
    }

    public async Task NotifyStageAsync(PlacementDrive d, DriveStage stage, IEnumerable<(int StudentId, StageOutcome Outcome, string? Note)> updates)
    {
        var canChoose = await slots.AnyFreeAsync(stage.Id, DateTime.UtcNow);
        foreach (var group in updates.GroupBy(u => (u.Outcome, u.Note)))
        {
            var (title, body) = group.Key.Outcome switch
            {
                StageOutcome.Shortlisted => ($"Shortlisted for {stage.Name}: {d.CompanyName}", ShortlistBody(stage)),
                StageOutcome.Cleared => ($"You cleared {stage.Name}: {d.CompanyName}", "Well done. Details of the next stage will follow."),
                StageOutcome.Selected => ($"You are selected: {d.CompanyName}", $"Congratulations! You have been selected for {d.RoleTitle}."),
                StageOutcome.Absent => ($"Marked absent: {d.CompanyName}", $"You were marked absent for {stage.Name}. Contact the placement office if this is wrong."),
                _ => ($"Update on {d.CompanyName}", $"You were not selected after {stage.Name}. Thank you for taking part; other drives are open to you.")
            };
            if (!string.IsNullOrWhiteSpace(group.Key.Note)) body += $"\nNote: {group.Key.Note.Trim()}";
            await notifications.NotifyAsync(group.Select(g => g.StudentId), title, body, NotificationType.Stage, $"/drives/{d.Id}");
        }

        string ShortlistBody(DriveStage s) =>
            (canChoose ? "Open the drive and choose your interview time." : s.ScheduledAt == null ? "The schedule will be shared soon." : $"Scheduled for {options.FormatLocal(s.ScheduledAt.Value)}.") +
            (string.IsNullOrWhiteSpace(s.Instructions) ? "" : $" {s.Instructions}");
    }

    // ---------- Opportunity assurance ----------

    public async Task<List<StudentProfile>> EligibleStudentsAsync(PlacementDrive d)
    {
        var (held, policy) = (await users.OffersHeldAsync(), await users.PolicyAsync());
        return (await users.ActiveStudentsAsync()).Where(s => EligibilityEvaluator.IsEligible(d, s, OfferStanding.For(held[s.UserId], d.Id, policy))).ToList();
    }

    public async Task<AssuranceDto> AssuranceAsync(int id)
    {
        var d = await RequireAsync(id);
        var eligible = await EligibleStudentsAsync(d);
        var responses = (await drives.ResponsesForDriveAsync(id)).ToDictionary(r => r.StudentId);
        var registered = (await registrations.StudentIdsAsync([id]))[id].ToHashSet();

        var rows = eligible.OrderBy(s => s.RollNumber).Select(s =>
        {
            var response = responses.GetValueOrDefault(s.UserId);
            return new { Registered = registered.Contains(s.UserId), Declined = response?.DeclinedAt != null, Dto = new AssuranceStudentDto(s.UserId, s.User.FullName, s.RollNumber, s.Department, response != null, response?.DeclineReason) };
        }).ToList();
        var waiting = rows.Where(r => !r.Registered && !r.Declined).Select(r => r.Dto).ToList();
        var declined = rows.Where(r => !r.Registered && r.Declined).Select(r => r.Dto).ToList();
        return new(rows.Count, rows.Count(r => r.Dto.Seen || r.Registered), rows.Count(r => r.Registered), declined.Count, waiting.Count, d.LastReminderAt, waiting, declined);
    }

    /// <summary>The assurance counts alone, for several drives, reading the students once.</summary>
    public async Task<List<DriveProgressDto>> ProgressAsync(List<PlacementDrive> list)
    {
        var ids = list.Select(d => d.Id).ToList();
        var (students, offers) = (await users.EligibilityProfilesAsync(), await users.OffersHeldAsync());
        var policy = await users.PolicyAsync();
        var (registered, declined) = (await registrations.StudentIdsAsync(ids), await drives.DeclinedIdsAsync(ids));
        var selected = await registrations.SelectedCountsAsync(ids);
        return list.Select(d =>
        {
            var responded = registered[d.Id].Concat(declined[d.Id]).ToHashSet();
            var eligible = students.Where(s => EligibilityEvaluator.IsEligible(d, s, OfferStanding.For(offers[s.UserId], d.Id, policy))).ToList();
            return new DriveProgressDto(d.Id, d.DisplayName, d.Status, d.RegistrationDeadline, eligible.Count, eligible.Count(s => responded.Contains(s.UserId)), registered[d.Id].Count(), selected.GetValueOrDefault(d.Id));
        }).ToList();
    }

    public async Task<int> RemindAsync(int id)
    {
        var d = await RequireAsync(id);
        if (!d.IsAccepting(DateTime.UtcNow)) throw ApiException.Conflict("Registration for this drive has closed.");
        if (d.LastReminderAt > DateTime.UtcNow.AddMinutes(-10)) throw ApiException.Conflict("A reminder went out less than 10 minutes ago.");
        var waiting = (await AssuranceAsync(id)).Waiting;
        d.LastReminderAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await notifications.NotifyAsync(waiting.Select(w => w.StudentId), $"Reminder: {d.DisplayName}",
            $"You are eligible but have not responded. Register or mark yourself not interested before {options.FormatLocal(d.RegistrationDeadline)}.", NotificationType.Drive, $"/drives/{id}");
        return waiting.Count;
    }

    // ---------- Helpers ----------

    private async Task<OfferStanding> StandingAsync(int studentId, int driveId) =>
        OfferStanding.For((await users.OffersHeldAsync(studentId))[studentId], driveId, await users.PolicyAsync());

    private async Task<DriveResponse> RecordViewAsync(int driveId, int studentId, bool save = true)
    {
        var row = await drives.FindResponseAsync(driveId, studentId);
        if (row != null) return row;
        db.DriveResponses.Add(row = new DriveResponse { DriveId = driveId, StudentId = studentId });
        if (!save) return row;
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException)
        {
            // The same student opened the page twice at once; the other request already stored the view.
            db.Entry(row).State = EntityState.Detached;
            row = await drives.FindResponseAsync(driveId, studentId) ?? row;
        }
        return row;
    }

    public async Task<PlacementDrive> RequireAsync(int id) => await drives.FindAsync(id) ?? throw ApiException.NotFound("Drive");

    private async Task<StudentProfile> RequireStudentAsync(int id) => await users.FindStudentAsync(id) ?? throw ApiException.NotFound("Student profile");

    private static void Apply(PlacementDrive d, DriveForm f)
    {
        if (f.Stages.Any(s => string.IsNullOrWhiteSpace(s.Name))) throw ApiException.BadRequest("Name every stage.");
        if (f.Stages.GroupBy(s => TabularFile.Normalise(s.Name)).Any(g => g.Count() > 1)) throw ApiException.BadRequest("Stage names must be different from each other.");
        d.CompanyName = f.CompanyName.Trim();
        d.CompanyWebsite = f.CompanyWebsite;
        d.RoleTitle = f.RoleTitle.Trim();
        d.JobType = f.JobType;
        d.Location = f.Location;
        d.Description = f.Description.Trim();
        d.PackageLpa = f.PackageLpa;
        d.StipendMonthly = f.StipendMonthly;
        d.MinCgpa = f.MinCgpa;
        d.MinTenthPercent = f.MinTenthPercent;
        d.MinTwelfthPercent = f.MinTwelfthPercent;
        d.MaxActiveBacklogs = f.MaxActiveBacklogs;
        d.Departments = f.Departments.Distinct().ToList();
        d.GraduationYears = f.GraduationYears.Distinct().Order().ToList();
        d.AllowPlacedStudents = f.AllowPlacedStudents;
        d.RegistrationDeadline = f.RegistrationDeadline!.Value;
        d.DriveDate = f.DriveDate;
    }

    public static DriveSummaryDto Summary(PlacementDrive d, int count) => new(
        d.Id, d.CompanyName, d.RoleTitle, d.JobType, d.Location, d.PackageLpa, d.StipendMonthly, d.RegistrationDeadline, d.DriveDate,
        d.Status, d.IsAccepting(DateTime.UtcNow), null, null, false, count);

    private static List<StageDto> Stages(PlacementDrive d) => d.Stages.OrderBy(s => s.Order).Select(s => new StageDto(s.Id, s.Order, s.Name, s.ScheduledAt, s.Instructions)).ToList();

    private static MyRegistrationDto Mine(DriveRegistration r) => new(r.Id, r.Status, r.CurrentStageId, r.CurrentOutcome, r.RegisteredAt,
        r.History.OrderBy(h => h.At).Select(h => new StageEventDto(h.StageName, h.Outcome, h.Note, h.At)).ToList(), r.Offer?.Status);

    private static DriveDetailDto Detail(PlacementDrive d, int count, EligibilityResult? eligibility, MyRegistrationDto? mine, bool declined) => new(
        d.Id, d.Status, d.IsAccepting(DateTime.UtcNow),
        new DriveForm
        {
            CompanyName = d.CompanyName, CompanyWebsite = d.CompanyWebsite, RoleTitle = d.RoleTitle, JobType = d.JobType, Location = d.Location,
            Description = d.Description, PackageLpa = d.PackageLpa, StipendMonthly = d.StipendMonthly, MinCgpa = d.MinCgpa,
            MinTenthPercent = d.MinTenthPercent, MinTwelfthPercent = d.MinTwelfthPercent, MaxActiveBacklogs = d.MaxActiveBacklogs,
            Departments = d.Departments, GraduationYears = d.GraduationYears, AllowPlacedStudents = d.AllowPlacedStudents,
            RegistrationDeadline = d.RegistrationDeadline, DriveDate = d.DriveDate,
            Stages = d.Stages.OrderBy(s => s.Order).Select(s => new StageForm { Id = s.Id, Name = s.Name, ScheduledAt = s.ScheduledAt, Instructions = s.Instructions }).ToList()
        },
        Stages(d), d.CreatedAt, d.PublishedAt, count, eligibility, mine, declined);
}
