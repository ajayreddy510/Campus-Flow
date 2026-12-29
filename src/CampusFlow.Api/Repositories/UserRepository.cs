using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Repositories;

public class UserRepository(AppDbContext db)
{
    public Task<User?> FindByEmailAsync(string email) =>
        db.Users.Include(u => u.Student).FirstOrDefaultAsync(u => u.Email == Clean(email));

    public Task<User?> FindAsync(int id) => db.Users.Include(u => u.Student).FirstOrDefaultAsync(u => u.Id == id);

    public Task<StudentProfile?> FindStudentAsync(int id) => db.Students.Include(s => s.User).FirstOrDefaultAsync(s => s.UserId == id);

    public Task<List<StudentProfile>> ActiveStudentsAsync() =>
        db.Students.Include(s => s.User).Where(s => s.User.IsActive).AsNoTracking().ToListAsync();

    /// <summary>Students holding an offer, optionally ignoring offers from one drive.</summary>
    public async Task<HashSet<int>> PlacedStudentIdsAsync(int? exceptDriveId = null) =>
        (await db.Registrations
            .Where(r => r.Status == RegistrationStatus.Selected && (exceptDriveId == null || r.DriveId != exceptDriveId))
            .Select(r => r.StudentId).Distinct().ToListAsync()).ToHashSet();

    public Task<bool> IsPlacedAsync(int studentId, int? exceptDriveId = null) =>
        db.Registrations.AnyAsync(r => r.StudentId == studentId && r.Status == RegistrationStatus.Selected && (exceptDriveId == null || r.DriveId != exceptDriveId));

    public async Task<(List<StudentProfile> Items, int Total)> SearchStudentsAsync(string? search, string? department, int? year, int page, int size)
    {
        var q = db.Students.Include(s => s.User).AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            q = q.Where(s => s.User.FullName.ToLower().Contains(term) || s.User.Email.Contains(term) || s.RollNumber.ToLower().Contains(term));
        }
        if (!string.IsNullOrEmpty(department)) q = q.Where(s => s.Department == department);
        if (year != null) q = q.Where(s => s.GraduationYear == year);
        var total = await q.CountAsync();
        return (await q.OrderBy(s => s.RollNumber).Skip((page - 1) * size).Take(size).ToListAsync(), total);
    }

    public Task<List<User>> StaffAsync() =>
        db.Users.Where(u => u.Role != UserRole.Student).OrderBy(u => u.FullName).AsNoTracking().ToListAsync();

    public static string Clean(string email) => email.Trim().ToLowerInvariant();
}
