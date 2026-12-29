using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Repositories;

public class DriveRepository(AppDbContext db)
{
    public Task<PlacementDrive?> FindAsync(int id) =>
        db.Drives.Include(d => d.Stages.OrderBy(s => s.Order)).FirstOrDefaultAsync(d => d.Id == id);

    public Task<List<PlacementDrive>> ListAsync(bool includeDrafts) =>
        db.Drives.Where(d => includeDrafts || d.Status != DriveStatus.Draft)
            .OrderByDescending(d => d.PublishedAt ?? d.CreatedAt).AsNoTracking().ToListAsync();

    public Task<List<PlacementDrive>> OpenPastDeadlineAsync(DateTime now) =>
        db.Drives.Where(d => d.Status == DriveStatus.Open && d.RegistrationDeadline <= now).ToListAsync();

    public Task<List<PlacementDrive>> DueForReminderAsync(DateTime now, DateTime until) =>
        db.Drives.Where(d => d.Status == DriveStatus.Open && !d.AutoReminderSent && d.RegistrationDeadline > now && d.RegistrationDeadline <= until).ToListAsync();

    /// <summary>Who marked themselves not interested in each of these drives.</summary>
    public async Task<ILookup<int, int>> DeclinedIdsAsync(IReadOnlyCollection<int> driveIds) =>
        (await db.DriveResponses.Where(r => driveIds.Contains(r.DriveId) && r.DeclinedAt != null)
            .Select(r => new { r.DriveId, r.StudentId }).ToListAsync()).ToLookup(r => r.DriveId, r => r.StudentId);

    public Task<List<DriveResponse>> ResponsesForDriveAsync(int driveId) =>
        db.DriveResponses.Where(r => r.DriveId == driveId).AsNoTracking().ToListAsync();

    public Task<List<DriveResponse>> ResponsesForStudentAsync(int studentId) =>
        db.DriveResponses.Where(r => r.StudentId == studentId).AsNoTracking().ToListAsync();

    public Task<DriveResponse?> FindResponseAsync(int driveId, int studentId) =>
        db.DriveResponses.FirstOrDefaultAsync(r => r.DriveId == driveId && r.StudentId == studentId);
}
