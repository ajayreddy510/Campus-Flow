using System.Globalization;
using CampusFlow.Api.Core;
using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Api.Repositories;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Services;

/// <summary>Offers to selected candidates: terms, letter, and the student's answer.</summary>
public class OfferService(
    AppDbContext db, OfferRepository offers, DriveRepository drives, DriveRegistrationRepository registrations,
    NotificationService notifications, AppOptions options)
{
    // ---------- Officers ----------

    public async Task<List<OfferCandidateDto>> ForDriveAsync(int driveId)
    {
        await RequireDriveAsync(driveId);
        return (await registrations.ForDriveAsync(driveId)).Where(r => r.Status == RegistrationStatus.Selected || r.Offer != null)
            .Select(r => new OfferCandidateDto(r.Id, r.Student.User.FullName, r.Student.RollNumber, r.Student.Department, r.Status == RegistrationStatus.Selected, r.Offer == null ? null : Dto(r.Offer))).ToList();
    }

    public async Task<int> IssueAsync(int driveId, IssueOffersRequest req)
    {
        var d = await RequireDriveAsync(driveId);
        if (d.Status is DriveStatus.Draft or DriveStatus.Cancelled) throw ApiException.Conflict("Offers can only be made for a published drive.");
        CheckDeadline(req.Offer);
        if (req.Offer.JoiningDate <= DateOnly.FromDateTime(DateTime.UtcNow)) throw ApiException.BadRequest("The joining date must be in the future.");
        var picked = (await registrations.ForDriveAsync(driveId)).Where(r => req.RegistrationIds.Contains(r.Id)).ToList();
        if (picked.Count == 0) throw ApiException.NotFound("Candidate");
        if (picked.FirstOrDefault(r => r.Status != RegistrationStatus.Selected) is { } notSelected) throw ApiException.Conflict($"{notSelected.Student.User.FullName} is not selected.");
        if (picked.FirstOrDefault(r => r.Offer is { IsLive: true }) is { } has) throw ApiException.Conflict($"{has.Student.User.FullName} already has an offer.");

        foreach (var r in picked)
        {
            // A new offer after a declined or withdrawn one starts clean, without the old letter.
            if (r.Offer == null) db.Offers.Add(r.Offer = new Offer { RegistrationId = r.Id });
            var o = r.Offer;
            Apply(o, req.Offer);
            (o.Status, o.IssuedAt, o.RespondedAt, o.DeclineReason, o.LetterName) = (OfferStatus.Offered, DateTime.UtcNow, null, null, null);
        }
        var ids = picked.Select(r => r.Id).ToList();
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            await db.OfferLetters.Where(l => ids.Contains(l.RegistrationId)).ExecuteDeleteAsync();
            await SaveAsync();
            await tx.CommitAsync();
        }
        await notifications.NotifyAsync(picked.Select(r => r.StudentId), $"You have an offer: {d.CompanyName}",
            $"{d.RoleTitle}{Pay(picked[0].Offer!)}. Reply before {options.FormatLocal(picked[0].Offer!.RespondBy)}.", NotificationType.Stage, "/offers");
        return picked.Count;
    }

    public async Task UpdateAsync(int registrationId, OfferForm f)
    {
        var o = await RequireAsync(registrationId);
        if (!o.IsLive) throw ApiException.Conflict("This offer is no longer open. Make a new one instead.");
        if (o.Status == OfferStatus.Accepted)
        {
            if (f.PackageLpa != o.PackageLpa || f.StipendMonthly != o.StipendMonthly) throw ApiException.Conflict("The student accepted this pay. To change it, withdraw the offer and make a new one.");
            f.RespondBy = o.RespondBy;
        }
        else if (f.RespondBy != o.RespondBy) CheckDeadline(f);
        Apply(o, f);
        await SaveAsync();
        await TellAsync(o, "Offer updated", $"The placement office changed your offer for {o.Registration.Drive.RoleTitle}. Open it to see the current terms.");
    }

    public async Task WithdrawAsync(int registrationId)
    {
        var o = await RequireAsync(registrationId);
        if (!o.IsLive) throw ApiException.Conflict("This offer is no longer open.");
        o.Status = OfferStatus.Withdrawn;
        o.Version++;
        await SaveAsync();
        await TellAsync(o, "Offer withdrawn", $"Your offer for {o.Registration.Drive.RoleTitle} was withdrawn. Contact the placement office for details.");
    }

    public async Task SaveLetterAsync(int registrationId, IFormFile? file)
    {
        var o = await RequireAsync(registrationId);
        if (!o.IsLive) throw ApiException.Conflict("This offer is no longer open.");
        var (content, name) = await PdfFile.ReadAsync(file, "offer letter");
        var letter = await db.OfferLetters.FirstOrDefaultAsync(l => l.RegistrationId == registrationId);
        if (letter == null) db.OfferLetters.Add(letter = new OfferLetter { RegistrationId = registrationId });
        letter.Content = content;
        o.LetterName = name;
        o.Version++;
        await SaveAsync();
        await TellAsync(o, "Offer letter ready", $"Your offer letter for {o.Registration.Drive.RoleTitle} is ready to download.");
    }

    public async Task DeleteLetterAsync(int registrationId)
    {
        var o = await RequireAsync(registrationId);
        await db.OfferLetters.Where(l => l.RegistrationId == registrationId).ExecuteDeleteAsync();
        o.LetterName = null;
        o.Version++;
        await SaveAsync();
    }

    public async Task<int> RemindAsync(int driveId)
    {
        var d = await RequireDriveAsync(driveId);
        var waiting = (await registrations.ForDriveAsync(driveId)).Where(r => r.Offer is { Status: OfferStatus.Offered } o && o.RespondBy > DateTime.UtcNow).ToList();
        if (waiting.Count == 0) throw ApiException.Conflict("Nobody has an open offer to answer.");
        foreach (var group in waiting.GroupBy(r => r.Offer!.RespondBy))
            await notifications.NotifyAsync(group.Select(r => r.StudentId), $"Reply to your offer: {d.CompanyName}", $"Accept or decline before {options.FormatLocal(group.Key)}.", NotificationType.Stage, "/offers");
        return waiting.Count;
    }

    public async Task<byte[]> ExportAsync(int driveId) => TabularFile.ToXlsx("Offers",
        ["Roll number", "Name", "Department", "Offer", "Package (LPA)", "Stipend per month", "Location", "Joining date", "Reply by", "Replied", "Reason declined", "Letter"],
        (await ForDriveAsync(driveId)).Select(c => new object?[]
        {
            c.RollNumber, c.FullName, c.Department, c.Offer?.Status.ToString() ?? "Not made", c.Offer?.Terms.PackageLpa, c.Offer?.Terms.StipendMonthly, c.Offer?.Terms.Location ?? "",
            c.Offer?.Terms.JoiningDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "", c.Offer == null ? "" : options.FormatLocal(c.Offer.Terms.RespondBy!.Value),
            c.Offer?.RespondedAt is { } at ? options.FormatLocal(at) : "", c.Offer?.DeclineReason ?? "", c.Offer?.LetterName == null ? "No" : "Yes"
        }));

    // ---------- Students ----------

    public async Task<List<MyOfferDto>> MineAsync(int studentId) =>
        (await offers.ForStudentAsync(studentId)).Select(o => new MyOfferDto(o.RegistrationId, o.Registration.DriveId, o.Registration.Drive.CompanyName, o.Registration.Drive.RoleTitle, Dto(o))).ToList();

    public async Task ReplyAsync(int registrationId, int studentId, OfferReply reply)
    {
        var o = await offers.FindAsync(registrationId);
        if (o == null || o.Registration.StudentId != studentId) throw ApiException.NotFound("Offer");
        if (o.Status != OfferStatus.Offered) throw ApiException.Conflict($"This offer is already {o.Status.ToString().ToLower()}.");
        if (o.RespondBy <= DateTime.UtcNow) throw ApiException.Conflict("The time to reply has passed. Contact the placement office.");
        if (o.Version != reply.Version) throw ApiException.Conflict("This offer has changed since you opened it. Check the new terms, then reply.");
        if (reply.Accept && await offers.AcceptedElsewhereAsync(studentId, registrationId) is { } other)
            throw ApiException.Conflict($"You have already accepted an offer from {other.Registration.Drive.CompanyName}. Contact the placement office to change it.");
        (o.Status, o.RespondedAt, o.DeclineReason) = (reply.Accept ? OfferStatus.Accepted : OfferStatus.Declined, DateTime.UtcNow, reply.Accept || string.IsNullOrWhiteSpace(reply.Reason) ? null : reply.Reason.Trim());
        o.Version++;
        await SaveAsync();
        var d = o.Registration.Drive;
        await notifications.NotifyAsync([studentId], $"Offer {o.Status.ToString().ToLower()}: {d.CompanyName}",
            reply.Accept ? $"You accepted {d.RoleTitle}.{(o.JoiningDate is { } j ? $" You join on {Day(j)}." : "")}" : $"You declined {d.RoleTitle}.", NotificationType.Stage, "/offers", push: false);
    }

    /// <summary>studentId is null for staff, who may open any letter.</summary>
    public async Task<(byte[] Content, string Name)> LetterAsync(int registrationId, int? studentId)
    {
        var o = await offers.FindAsync(registrationId);
        if (o == null || studentId != null && (o.Registration.StudentId != studentId || !o.IsLive)) throw ApiException.NotFound("Offer letter");
        var content = await db.OfferLetters.Where(l => l.RegistrationId == registrationId).Select(l => l.Content).FirstOrDefaultAsync() ?? throw ApiException.NotFound("Offer letter");
        return (content, PdfFile.SafeName($"{o.Registration.Drive.CompanyName} offer {o.Registration.Student.RollNumber}"));
    }

    // ---------- Reminders ----------

    public async Task RemindDueAsync()
    {
        var now = DateTime.UtcNow;
        foreach (var o in await offers.DueForReminderAsync(now, now.AddHours(24)))
        {
            o.ReminderSent = true;
            // Skip one the student is answering right now; the next run looks again.
            try { await db.SaveChangesAsync(); } catch (DbUpdateConcurrencyException) { db.Entry(o).State = EntityState.Detached; continue; }
            await TellAsync(o, "Reply to your offer", $"Accept or decline before {options.FormatLocal(o.RespondBy)}.");
        }
    }

    // ---------- Helpers ----------

    private async Task<PlacementDrive> RequireDriveAsync(int id) => await drives.FindAsync(id) ?? throw ApiException.NotFound("Drive");
    private async Task<Offer> RequireAsync(int id) => await offers.FindAsync(id) ?? throw ApiException.NotFound("Offer");

    private static void CheckDeadline(OfferForm f)
    {
        if (f.RespondBy <= DateTime.UtcNow) throw ApiException.BadRequest("The date to reply by must be in the future.");
    }

    private static void Apply(Offer o, OfferForm f)
    {
        if (o.RespondBy != f.RespondBy) o.ReminderSent = f.RespondBy <= DateTime.UtcNow.AddHours(24);
        (o.PackageLpa, o.StipendMonthly, o.Location, o.JoiningDate, o.RespondBy, o.Note) = (f.PackageLpa, f.StipendMonthly, Blank(f.Location), f.JoiningDate, f.RespondBy!.Value, Blank(f.Note));
        o.Version++;
    }

    private async Task SaveAsync()
    {
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { throw ApiException.Conflict("This offer was changed at the same moment. Reload and try again."); }
    }

    private Task TellAsync(Offer o, string title, string body) =>
        notifications.NotifyAsync([o.Registration.StudentId], $"{title}: {o.Registration.Drive.CompanyName}", body, NotificationType.Stage, "/offers");

    private static OfferDto Dto(Offer o) => new(o.Status,
        new OfferForm { PackageLpa = o.PackageLpa, StipendMonthly = o.StipendMonthly, Location = o.Location, JoiningDate = o.JoiningDate, RespondBy = o.RespondBy, Note = o.Note },
        o.IssuedAt, o.RespondedAt, o.DeclineReason, o.LetterName, o.Version);

    private static string Pay(Offer o) => o.PackageLpa != null ? $", ₹{o.PackageLpa:0.##} LPA" : "";
    private static string Day(DateOnly d) => d.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
    private static string? Blank(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
}
