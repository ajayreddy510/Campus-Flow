using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Repositories;

public class InterviewSlotRepository(AppDbContext db)
{
    /// <summary>Slots of drives that are still running.</summary>
    private IQueryable<InterviewSlot> Live => db.InterviewSlots.Where(s => s.Drive.Status == DriveStatus.Open || s.Drive.Status == DriveStatus.Closed);

    public Task<List<InterviewSlot>> ForDriveAsync(int driveId) =>
        db.InterviewSlots.Include(s => s.Stage).Include(s => s.Registration!).ThenInclude(r => r.Student).ThenInclude(s => s.User)
            .Where(s => s.DriveId == driveId).OrderBy(s => s.StartsAt).ThenBy(s => s.Place).AsNoTracking().ToListAsync();

    public Task<InterviewSlot?> FindAsync(int driveId, int slotId) =>
        db.InterviewSlots.Include(s => s.Stage).Include(s => s.Registration).AsNoTracking().FirstOrDefaultAsync(s => s.Id == slotId && s.DriveId == driveId);

    public Task<List<InterviewSlot>> FreeAsync(int stageId, DateTime after) =>
        db.InterviewSlots.Where(s => s.StageId == stageId && s.RegistrationId == null && s.StartsAt > after).OrderBy(s => s.StartsAt).ThenBy(s => s.Id).AsNoTracking().ToListAsync();

    public Task<bool> AnyFreeAsync(int stageId, DateTime after) => db.InterviewSlots.AnyAsync(s => s.StageId == stageId && s.RegistrationId == null && s.StartsAt > after);
    public Task<bool> AnyForStageAsync(int stageId, DateTime after) => db.InterviewSlots.AnyAsync(s => s.StageId == stageId && s.StartsAt > after);
    public Task<bool> StageHasSlotsAsync(int stageId) => db.InterviewSlots.AnyAsync(s => s.StageId == stageId);

    public Task<List<InterviewSlot>> AtPlacesAsync(List<string> places, DateTime from, DateTime to) =>
        Live.Where(s => places.Contains(s.Place) && s.StartsAt > from && s.StartsAt < to).AsNoTracking().ToListAsync();

    public Task<List<InterviewSlot>> ForStudentAsync(int studentId) =>
        Live.Include(s => s.Drive).Where(s => s.Registration!.StudentId == studentId).AsNoTracking().ToListAsync();

    public Task<List<InterviewSlot>> DueForReminderAsync(DateTime now, DateTime until) =>
        Live.Include(s => s.Drive).Include(s => s.Stage).Include(s => s.Registration)
            .Where(s => s.RegistrationId != null && !s.ReminderSent && s.StartsAt > now && s.StartsAt <= until).ToListAsync();

    /// <summary>Takes a free slot. The condition makes this safe when two students choose it at once.</summary>
    public async Task<bool> ClaimAsync(int slotId, int registrationId, bool reminderSent) =>
        await db.InterviewSlots.Where(s => s.Id == slotId && s.RegistrationId == null)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.RegistrationId, registrationId).SetProperty(s => s.ReminderSent, reminderSent)) == 1;

    public Task ReleaseAsync(int stageId, int registrationId) =>
        db.InterviewSlots.Where(s => s.StageId == stageId && s.RegistrationId == registrationId).ExecuteUpdateAsync(u => u.SetProperty(s => s.RegistrationId, (int?)null));

    /// <summary>Frees coming interviews of candidates who are no longer shortlisted for that stage.</summary>
    public Task ReleaseStaleAsync(int driveId, DateTime now) =>
        db.InterviewSlots.Where(s => s.DriveId == driveId && s.StartsAt > now && s.RegistrationId != null
                && !db.Registrations.Any(r => r.Id == s.RegistrationId && r.CurrentStageId == s.StageId && r.CurrentOutcome == StageOutcome.Shortlisted))
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.RegistrationId, (int?)null));
}
