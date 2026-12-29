using System.Data.Common;
using CampusFlow.Api.Core;
using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Api.Repositories;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Services;

/// <summary>Interview times: officers publish them, shortlisted candidates choose one each.</summary>
public class SchedulingService(
    AppDbContext db, InterviewSlotRepository slots, DriveRegistrationRepository registrations, PlacementDriveService drives,
    NotificationService notifications, AppOptions options)
{
    /// <summary>Students can move or give up a time until this long before it starts.</summary>
    private static readonly TimeSpan ChangeCutoff = TimeSpan.FromHours(2);

    // ---------- Officers ----------

    public async Task<List<InterviewSlotDto>> ListAsync(int driveId)
    {
        await drives.RequireAsync(driveId);
        return (await slots.ForDriveAsync(driveId)).Select(s => new InterviewSlotDto(s.Id, s.StageId, s.StartsAt, s.DurationMinutes, s.Place,
            s.RegistrationId, s.Registration?.Student.User.FullName, s.Registration?.Student.RollNumber)).ToList();
    }

    public async Task<int> CreateAsync(int driveId, SlotBatchForm f)
    {
        var d = await RequireRunningAsync(driveId);
        var stage = d.Stages.FirstOrDefault(s => s.Id == f.StageId) ?? throw ApiException.NotFound("Stage");
        if (f.StartsAt <= DateTime.UtcNow) throw ApiException.BadRequest("The first interview must be in the future.");
        var places = f.Places.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();
        if (places.Count == 0) throw ApiException.BadRequest("Enter a room or meeting link.");
        if (places.Any(p => p.Length > 300)) throw ApiException.BadRequest("Keep each room or link under 300 characters.");
        if (places.Count * f.PerPanel > SlotBatchForm.MaxSlots) throw ApiException.BadRequest($"Add at most {SlotBatchForm.MaxSlots} times at once.");

        var step = f.DurationMinutes + f.GapMinutes;
        var made = places.SelectMany(p => Enumerable.Range(0, f.PerPanel).Select(i => new InterviewSlot
        {
            DriveId = driveId, StageId = stage.Id, StartsAt = f.StartsAt!.Value.AddMinutes(i * step), DurationMinutes = f.DurationMinutes, Place = p
        })).ToList();
        // No interview is longer than four hours, so nothing that started earlier can still be running.
        var taken = await slots.AtPlacesAsync(places, made[0].StartsAt.AddHours(-4), made[^1].EndsAt);
        if (taken.FirstOrDefault(t => made.Any(m => m.Place == t.Place && m.StartsAt < t.EndsAt && t.StartsAt < m.EndsAt)) is { } clash)
            throw ApiException.Conflict($"{(clash.Place.Length > 60 ? "This link" : clash.Place)} already has an interview at {options.FormatLocal(clash.StartsAt)}.");
        db.InterviewSlots.AddRange(made);
        await db.SaveChangesAsync();
        if (f.Notify) await InviteAsync(d, stage);
        return made.Count;
    }

    /// <summary>Tells shortlisted candidates without a time to choose one.</summary>
    public async Task<int> InviteAsync(int driveId, int stageId)
    {
        var d = await RequireRunningAsync(driveId);
        var stage = d.Stages.FirstOrDefault(s => s.Id == stageId) ?? throw ApiException.NotFound("Stage");
        if (!await slots.AnyFreeAsync(stageId, DateTime.UtcNow)) throw ApiException.Conflict("Every interview time is taken. Add more first.");
        return await InviteAsync(d, stage);
    }

    private async Task<int> InviteAsync(PlacementDrive d, DriveStage stage)
    {
        var booked = (await slots.ForDriveAsync(d.Id)).Where(s => s.StageId == stage.Id && s.RegistrationId != null).Select(s => s.RegistrationId).ToHashSet();
        var waiting = (await registrations.ForDriveAsync(d.Id)).Where(r => IsShortlisted(r, stage.Id) && !booked.Contains(r.Id)).Select(r => r.StudentId).ToList();
        await notifications.NotifyAsync(waiting, $"Choose your interview time: {d.CompanyName}", $"Times for {stage.Name} are open. Choose one before they are taken.", NotificationType.Stage, $"/drives/{d.Id}");
        return waiting.Count;
    }

    public async Task AssignAsync(int driveId, int slotId, int? registrationId)
    {
        var d = await RequireRunningAsync(driveId);
        var slot = await slots.FindAsync(driveId, slotId) ?? throw ApiException.NotFound("Interview time");
        if (slot.StartsAt <= DateTime.UtcNow) throw ApiException.Conflict("This interview time has passed.");
        if (registrationId == null)
        {
            if (slot.Registration == null) return;
            await slots.ReleaseAsync(slot.StageId, slot.Registration.Id);
            await TellRemovedAsync(d, slot);
            return;
        }
        var r = (await registrations.ForDriveAsync(driveId)).FirstOrDefault(r => r.Id == registrationId) ?? throw ApiException.NotFound("Candidate");
        if (!IsShortlisted(r, slot.StageId)) throw ApiException.Conflict($"{r.Student.User.FullName} is not shortlisted for {slot.Stage.Name}.");
        await TakeAsync([slot], r, r.Student.User.FullName + " has");
        await TellBookedAsync(d, slot, r.StudentId);
    }

    public async Task DeleteAsync(int driveId, int slotId)
    {
        var d = await drives.RequireAsync(driveId);
        var slot = await slots.FindAsync(driveId, slotId) ?? throw ApiException.NotFound("Interview time");
        await db.InterviewSlots.Where(s => s.Id == slotId).ExecuteDeleteAsync();
        if (slot.Registration != null && slot.StartsAt > DateTime.UtcNow) await TellRemovedAsync(d, slot);
    }

    public async Task<byte[]> ExportAsync(int driveId)
    {
        await drives.RequireAsync(driveId);
        return TabularFile.ToXlsx("Interviews", ["Stage", "Starts", "Minutes", "Place", "Roll number", "Name", "Email", "Department", "CGPA"],
            (await slots.ForDriveAsync(driveId)).Select(s =>
            {
                var p = s.Registration?.Student;
                return new object?[] { s.Stage.Name, options.FormatLocal(s.StartsAt), s.DurationMinutes, s.Place, p?.RollNumber ?? "", p?.User.FullName ?? "", p?.User.Email ?? "", p?.Department ?? "", p == null ? "" : p.Cgpa };
            }));
    }

    // ---------- Students ----------

    public async Task<MyInterviewDto> MineAsync(int driveId, int studentId)
    {
        var d = await drives.RequireAsync(driveId);
        var r = await registrations.FindAsync(driveId, studentId);
        var stage = d.Stages.FirstOrDefault(s => s.Id == r?.CurrentStageId);
        var none = new MyInterviewDto(null, null, []);
        if (r == null || stage == null || !IsShortlisted(r, stage.Id) || !IsRunning(d)) return none;

        var now = DateTime.UtcNow;
        var booked = (await slots.ForStudentAsync(studentId)).FirstOrDefault(s => s.StageId == stage.Id);
        if (booked == null && !await slots.AnyForStageAsync(stage.Id, now)) return none;
        // Parallel panels offer the same time, so show it once.
        var free = (await slots.FreeAsync(stage.Id, now)).DistinctBy(s => (s.StartsAt, s.DurationMinutes)).Select(s => new SlotTimeDto(s.Id, s.StartsAt, s.DurationMinutes)).ToList();
        return new(stage.Name, booked == null ? null : new(booked.Id, booked.StartsAt, booked.DurationMinutes, booked.Place, booked.StartsAt - now > ChangeCutoff), free);
    }

    public async Task BookAsync(int driveId, int slotId, int studentId)
    {
        var (d, r, slot) = await RequireMineAsync(driveId, slotId, studentId);
        if (slot.StartsAt <= DateTime.UtcNow) throw ApiException.Conflict("This time has passed. Choose another.");
        var current = (await slots.ForStudentAsync(studentId)).FirstOrDefault(s => s.StageId == slot.StageId);
        if (current?.Id == slotId) return;
        if (current != null) RequireChangeable(current);
        // Students see one entry per time. If that panel has gone, another free one at the same time will do.
        var same = (await slots.FreeAsync(slot.StageId, DateTime.UtcNow)).Where(s => s.Id != slotId && s.StartsAt == slot.StartsAt && s.DurationMinutes == slot.DurationMinutes).ToList();
        foreach (var s in same) s.Stage = slot.Stage;
        await TellBookedAsync(d, await TakeAsync([slot, .. same], r, "You have"), studentId);
    }

    public async Task CancelAsync(int driveId, int slotId, int studentId)
    {
        var (_, r, slot) = await RequireMineAsync(driveId, slotId, studentId);
        if (slot.RegistrationId != r.Id) throw ApiException.NotFound("Interview time");
        RequireChangeable(slot);
        await slots.ReleaseAsync(slot.StageId, r.Id);
    }

    public async Task<List<InterviewToBookDto>> ToBookAsync(IEnumerable<MyApplicationDto> active, int studentId)
    {
        var result = new List<InterviewToBookDto>();
        var booked = (await slots.ForStudentAsync(studentId)).Select(s => s.StageId).ToHashSet();
        foreach (var a in active.Where(a => a.Registration is { CurrentOutcome: StageOutcome.Shortlisted, CurrentStageId: not null }))
        {
            var stage = a.Stages.FirstOrDefault(s => s.Id == a.Registration.CurrentStageId);
            if (stage != null && !booked.Contains(stage.Id) && await slots.AnyFreeAsync(stage.Id, DateTime.UtcNow)) result.Add(new(a.DriveId, a.CompanyName, stage.Name));
        }
        return result;
    }

    // ---------- Reminders ----------

    public async Task RemindDueAsync()
    {
        var now = DateTime.UtcNow;
        foreach (var s in await slots.DueForReminderAsync(now, now.AddHours(24)))
        {
            s.ReminderSent = true;
            await notifications.NotifyAsync([s.Registration!.StudentId], $"Interview soon: {s.Drive.CompanyName}", Describe(s), NotificationType.Stage, $"/drives/{s.DriveId}");
        }
    }

    // ---------- Helpers ----------

    private static bool IsRunning(PlacementDrive d) => d.Status is DriveStatus.Open or DriveStatus.Closed;
    private static bool IsShortlisted(DriveRegistration r, int stageId) => r.Status == RegistrationStatus.InProgress && r.CurrentStageId == stageId && r.CurrentOutcome == StageOutcome.Shortlisted;

    private async Task<PlacementDrive> RequireRunningAsync(int driveId)
    {
        var d = await drives.RequireAsync(driveId);
        return IsRunning(d) ? d : throw ApiException.Conflict("Interviews can only be scheduled while a drive is open or closed for registration.");
    }

    private async Task<(PlacementDrive, DriveRegistration, InterviewSlot)> RequireMineAsync(int driveId, int slotId, int studentId)
    {
        var d = await RequireRunningAsync(driveId);
        var slot = await slots.FindAsync(driveId, slotId) ?? throw ApiException.NotFound("Interview time");
        var r = await registrations.FindAsync(driveId, studentId);
        return r != null && IsShortlisted(r, slot.StageId) ? (d, r, slot) : throw ApiException.Forbidden("You are not shortlisted for this interview.");
    }

    private static void RequireChangeable(InterviewSlot s)
    {
        if (s.StartsAt - DateTime.UtcNow <= ChangeCutoff) throw ApiException.Conflict("Your interview starts in under 2 hours. Contact the placement office to change it.");
    }

    /// <summary>Moves the candidate to the first of these slots still free, all at one time, giving up any other time for the stage. If none is left they keep the old one.</summary>
    private async Task<InterviewSlot> TakeAsync(List<InterviewSlot> choices, DriveRegistration r, string who)
    {
        var slot = choices[0];
        var clash = (await slots.ForStudentAsync(r.StudentId)).FirstOrDefault(s => s.StageId != slot.StageId && s.StartsAt < slot.EndsAt && slot.StartsAt < s.EndsAt);
        if (clash != null) throw ApiException.Conflict($"{who} another interview then, with {clash.Drive.CompanyName} at {options.FormatLocal(clash.StartsAt)}.");
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await slots.ReleaseAsync(slot.StageId, r.Id);
            // A confirmation sent within the last day already serves as the reminder.
            foreach (var s in choices)
            {
                if (!await slots.ClaimAsync(s.Id, r.Id, s.StartsAt <= DateTime.UtcNow.AddHours(24))) continue;
                await tx.CommitAsync();
                return s;
            }
            throw ApiException.Conflict("This time has just been taken. Choose another.");
        }
        catch (DbException)
        {
            // The same candidate was given two times at once, and the unique index refused the second.
            throw ApiException.Conflict("Another change was made at the same moment. Reload and check the time.");
        }
    }

    private Task TellBookedAsync(PlacementDrive d, InterviewSlot s, int studentId) =>
        notifications.NotifyAsync([studentId], $"Interview booked: {d.CompanyName}", Describe(s), NotificationType.Stage, $"/drives/{d.Id}");

    private Task TellRemovedAsync(PlacementDrive d, InterviewSlot s) =>
        notifications.NotifyAsync([s.Registration!.StudentId], $"Interview time removed: {d.CompanyName}",
            $"Your {s.Stage.Name} on {options.FormatLocal(s.StartsAt)} was removed by the placement office. Open the drive to see if you can choose another time.", NotificationType.Stage, $"/drives/{d.Id}");

    private string Describe(InterviewSlot s) => $"{s.Stage.Name}: {options.FormatLocal(s.StartsAt)}, {s.DurationMinutes} minutes. Place: {s.Place}";
}
