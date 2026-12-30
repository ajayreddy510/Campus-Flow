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

    /// <summary>Active students with only what the eligibility rules read, which is much lighter than whole profiles.</summary>
    public Task<List<StudentProfile>> EligibilityProfilesAsync() =>
        db.Students.Where(s => s.User.IsActive).Select(s => new StudentProfile
        {
            UserId = s.UserId, Department = s.Department, GraduationYear = s.GraduationYear, Cgpa = s.Cgpa,
            TenthPercent = s.TenthPercent, TwelfthPercent = s.TwelfthPercent, ActiveBacklogs = s.ActiveBacklogs
        }).AsNoTracking().ToListAsync();

    /// <summary>Every offer held, by student. An offer's own pay is used once there is one.</summary>
    public async Task<ILookup<int, HeldOffer>> OffersHeldAsync(int? studentId = null) =>
        (await db.Registrations.Where(DriveRegistration.HoldsOffer).Where(r => studentId == null || r.StudentId == studentId)
            .Select(r => new { r.StudentId, r.DriveId, Lpa = r.Offer != null ? r.Offer.PackageLpa : r.Drive.PackageLpa }).ToListAsync()).ToLookup(r => r.StudentId, r => new HeldOffer(r.DriveId, r.Lpa));

    public async Task<PlacementPolicy> PolicyAsync() => await db.Policies.AsNoTracking().FirstOrDefaultAsync() ?? new();

    public async Task<HashSet<int>> PlacedStudentIdsAsync() =>
        (await db.Registrations
            .Where(DriveRegistration.HoldsOffer)
            .Select(r => r.StudentId).Distinct().ToListAsync()).ToHashSet();

    public Task<bool> IsPlacedAsync(int studentId) =>
        db.Registrations.Where(DriveRegistration.HoldsOffer).AnyAsync(r => r.StudentId == studentId);

    public async Task<(List<StudentProfile> Items, int Total)> SearchStudentsAsync(string? search, string? department, int? year, string? status, int page, int size)
    {
        var q = db.Students.Include(s => s.User).AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            q = q.Where(s => s.User.FullName.ToLower().Contains(term) || s.User.Email.Contains(term) || s.RollNumber.ToLower().Contains(term));
        }
        if (!string.IsNullOrEmpty(department)) q = q.Where(s => s.Department == department);
        if (year != null) q = q.Where(s => s.GraduationYear == year);
        q = status switch
        {
            "waiting" => q.Where(s => s.User.IsActive && s.User.ActivatedAt == null),
            "active" => q.Where(s => s.User.IsActive && s.User.ActivatedAt != null),
            "deactivated" => q.Where(s => !s.User.IsActive),
            "no-marks" => q.Where(s => s.User.IsActive && (s.Cgpa == 0 || s.TenthPercent == 0 || s.TwelfthPercent == 0)),
            _ => q
        };
        var total = await q.CountAsync();
        return (await q.OrderBy(s => s.RollNumber).Skip((page - 1) * size).Take(size).ToListAsync(), total);
    }

    public Task<List<User>> StaffAsync() =>
        db.Users.Where(u => u.Role != UserRole.Student).OrderBy(u => u.FullName).AsNoTracking().ToListAsync();

    public static string Clean(string email) => email.Trim().ToLowerInvariant();
}
