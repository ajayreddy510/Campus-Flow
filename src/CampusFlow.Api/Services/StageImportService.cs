using CampusFlow.Api.Core;
using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Api.Repositories;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Services;

/// <summary>Imports recruitment-stage results for a drive from a spreadsheet, with a dry-run preview.</summary>
public class StageImportService(AppDbContext db, PlacementDriveService drives, InterviewSlotRepository slots, DriveRegistrationRepository registrations)
{
    private static readonly Dictionary<string, StageOutcome> Outcomes = new()
    {
        ["shortlisted"] = StageOutcome.Shortlisted, ["shortlist"] = StageOutcome.Shortlisted, ["scheduled"] = StageOutcome.Shortlisted,
        ["cleared"] = StageOutcome.Cleared, ["clear"] = StageOutcome.Cleared, ["pass"] = StageOutcome.Cleared, ["passed"] = StageOutcome.Cleared, ["qualified"] = StageOutcome.Cleared,
        ["selected"] = StageOutcome.Selected, ["offer"] = StageOutcome.Selected, ["offered"] = StageOutcome.Selected, ["hired"] = StageOutcome.Selected,
        ["rejected"] = StageOutcome.Rejected, ["reject"] = StageOutcome.Rejected, ["fail"] = StageOutcome.Rejected, ["failed"] = StageOutcome.Rejected, ["notselected"] = StageOutcome.Rejected,
        ["absent"] = StageOutcome.Absent, ["noshow"] = StageOutcome.Absent
    };

    public async Task<ImportResultDto> ImportAsync(int driveId, IFormFile? file, bool commit, bool addMissing, bool notify, int officerId)
    {
        var drive = await drives.RequireAsync(driveId);
        if (drive.Status is DriveStatus.Draft or DriveStatus.Cancelled) throw ApiException.Conflict("Results can only be imported for a published drive.");
        var stages = drive.Stages.ToDictionary(s => TabularFile.Normalise(s.Name));
        var rows = await TabularFile.ReadAsync(file);

        var students = await db.Students.Include(s => s.User).ToListAsync();
        var byRoll = students.ToDictionary(s => s.RollNumber.ToLowerInvariant());
        var byEmail = students.ToDictionary(s => s.User.Email);
        var existing = (await registrations.ForDriveAsync(driveId)).ToDictionary(r => r.StudentId);

        var report = new List<ImportRowDto>();
        var updates = new List<(DriveStage Stage, int StudentId, StageOutcome Outcome, string? Note)>();
        var seen = new HashSet<(int, int)>();
        int created = 0, updated = 0, unchanged = 0;

        foreach (var row in rows)
        {
            var roll = row.Get("Roll number", "Roll no", "Roll", "Registration number", "Reg no");
            var email = row.Get("Email", "Email address", "Mail");
            var stageName = row.Get("Stage", "Round", "Stage name");
            var outcomeText = row.Get("Outcome", "Result", "Status");
            var note = row.Get("Note", "Notes", "Remarks", "Remark", "Comment");
            var key = roll.Length > 0 ? roll : email;
            var student = byRoll.GetValueOrDefault(roll.ToLowerInvariant()) ?? byEmail.GetValueOrDefault(email.ToLowerInvariant());

            string? error = null;
            if (key.Length == 0) error = "Add a roll number or email.";
            else if (student == null) error = "No student has this roll number or email.";
            else if (!stages.ContainsKey(TabularFile.Normalise(stageName))) error = stageName.Length == 0 ? "Stage is missing." : $"\"{stageName}\" is not a stage of this drive.";
            else if (!Outcomes.ContainsKey(TabularFile.Normalise(outcomeText))) error = outcomeText.Length == 0 ? "Outcome is missing." : $"\"{outcomeText}\" is not a known outcome.";
            else if (note.Length > 500) error = "The note is longer than 500 characters.";
            if (error != null) { report.Add(new(row.Number, key, student?.User.FullName, "", false, error)); continue; }

            var stage = stages[TabularFile.Normalise(stageName)];
            var outcome = Outcomes[TabularFile.Normalise(outcomeText)];
            var registration = existing.GetValueOrDefault(student!.UserId);
            if (!seen.Add((student.UserId, stage.Id))) error = "This student and stage appear twice in the file.";
            else if (registration == null && !addMissing) error = "This student is not registered for the drive.";
            else if (registration?.Status == RegistrationStatus.Withdrawn) error = "This student withdrew from the drive.";
            if (error != null) { report.Add(new(row.Number, key, student.User.FullName, "", false, error)); continue; }

            if (registration != null && registration.CurrentStageId == stage.Id && registration.CurrentOutcome == outcome)
            {
                unchanged++;
                report.Add(new(row.Number, key, student.User.FullName, "No change", true, null));
                continue;
            }
            if (registration?.Offer is { IsLive: true })
            {
                report.Add(new(row.Number, key, student.User.FullName, "", false, "This student has an offer. Withdraw it before changing their result."));
                continue;
            }
            if (registration == null)
            {
                registration = new DriveRegistration { DriveId = driveId, StudentId = student.UserId, Status = RegistrationStatus.Registered };
                registrations.Add(registration);
                existing[student.UserId] = registration;
                created++;
            }
            else updated++;
            PlacementDriveService.RecordStage(registration, stage, outcome, note, officerId);
            updates.Add((stage, student.UserId, outcome, note.Length == 0 ? null : note));
            report.Add(new(row.Number, key, student.User.FullName, $"{stage.Name}: {outcome}", true, null));
        }

        // A preview runs the same code and simply never saves.
        if (commit)
        {
            await db.SaveChangesAsync();
            await slots.ReleaseStaleAsync(driveId, DateTime.UtcNow);
            if (notify)
            {
                // A file can hold several rounds per student; only the last one is news.
                foreach (var group in updates.GroupBy(u => u.StudentId).Select(g => g.Last()).GroupBy(u => u.Stage))
                    await drives.NotifyStageAsync(drive, group.Key, group.Select(u => (u.StudentId, u.Outcome, u.Note)));
            }
        }
        var valid = report.Count(r => r.Ok);
        return new(commit, rows.Count, valid, rows.Count - valid, created, updated, unchanged, report);
    }

    public async Task<byte[]> TemplateAsync(int driveId)
    {
        var drive = await drives.RequireAsync(driveId);
        var stage = drive.Stages.FirstOrDefault()?.Name ?? "Online assessment";
        var candidates = (await registrations.ForDriveAsync(driveId)).Where(r => r.Status is RegistrationStatus.Registered or RegistrationStatus.InProgress).ToList();
        return TabularFile.ToXlsx("Results", ["Roll number", "Name", "Stage", "Outcome", "Note"],
            candidates.Select(c => new object?[] { c.Student.RollNumber, c.Student.User.FullName, c.CurrentStage?.Name ?? stage, "", "" }));
    }
}
