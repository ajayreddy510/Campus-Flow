using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Repositories;

public class DriveRegistrationRepository(AppDbContext db)
{
    public Task<DriveRegistration?> FindAsync(int driveId, int studentId) =>
        db.Registrations.Include(r => r.Offer).Include(r => r.History.OrderBy(h => h.At)).FirstOrDefaultAsync(r => r.DriveId == driveId && r.StudentId == studentId);

    public Task<List<DriveRegistration>> ForDriveAsync(int driveId) =>
        db.Registrations.Include(r => r.Student).ThenInclude(s => s.User).Include(r => r.CurrentStage).Include(r => r.Offer)
            .Where(r => r.DriveId == driveId).OrderBy(r => r.Student.RollNumber).ToListAsync();

    public Task<List<DriveRegistration>> ForStudentAsync(int studentId) =>
        db.Registrations.Include(r => r.Drive).ThenInclude(d => d.Stages.OrderBy(s => s.Order)).Include(r => r.History.OrderBy(h => h.At)).Include(r => r.Offer)
            .Where(r => r.StudentId == studentId).OrderByDescending(r => r.RegisteredAt).AsSplitQuery().AsNoTracking().ToListAsync();

    /// <summary>Counts live registrations per drive; withdrawn ones are ignored.</summary>
    public Task<Dictionary<int, int>> CountsAsync() =>
        db.Registrations.Where(r => r.Status != RegistrationStatus.Withdrawn)
            .GroupBy(r => r.DriveId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);

    public Task<int> CountAsync(int driveId) =>
        db.Registrations.CountAsync(r => r.DriveId == driveId && r.Status != RegistrationStatus.Withdrawn);

    /// <summary>Who has a live registration on each of these drives.</summary>
    public async Task<ILookup<int, int>> StudentIdsAsync(IReadOnlyCollection<int> driveIds) =>
        (await db.Registrations.Where(r => driveIds.Contains(r.DriveId) && r.Status != RegistrationStatus.Withdrawn)
            .Select(r => new { r.DriveId, r.StudentId }).ToListAsync()).ToLookup(r => r.DriveId, r => r.StudentId);

    public Task<Dictionary<int, int>> SelectedCountsAsync(IReadOnlyCollection<int> driveIds) =>
        db.Registrations.Where(r => driveIds.Contains(r.DriveId) && r.Status == RegistrationStatus.Selected)
            .GroupBy(r => r.DriveId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);

    public Task<bool> StageInUseAsync(int stageId) => db.Registrations.AnyAsync(r => r.CurrentStageId == stageId);

    public void Add(DriveRegistration registration) => db.Registrations.Add(registration);
}
