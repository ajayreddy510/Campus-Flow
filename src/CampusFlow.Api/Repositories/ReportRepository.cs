using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Repositories;

public record ReportStudent(int Id, string RollNumber, string Name, string Email, string Department, int Year, double Cgpa);

public record ReportEntry(int StudentId, int DriveId, string Company, string Role, bool HoldsOffer, OfferStatus? Offer, double? PackageLpa, double? Stipend, DateOnly? JoiningDate)
{
    public bool Accepted => HoldsOffer && Offer == OfferStatus.Accepted;
}

public class ReportRepository(AppDbContext db)
{
    private IQueryable<StudentProfile> Students(int? year, string? department) =>
        db.Students.Where(s => s.User.IsActive && (year == null || s.GraduationYear == year) && (department == null || s.Department == department));

    public Task<List<ReportStudent>> StudentsAsync(int? year, string? department) =>
        Students(year, department).OrderBy(s => s.RollNumber)
            .Select(s => new ReportStudent(s.UserId, s.RollNumber, s.User.FullName, s.User.Email, s.Department, s.GraduationYear, s.Cgpa)).ToListAsync();

    /// <summary>Every registration that was not withdrawn. An offer's own pay is used once there is one.</summary>
    public async Task<List<ReportEntry>> EntriesAsync(int? year, string? department)
    {
        var students = Students(year, department);
        var held = db.Registrations.Where(DriveRegistration.HoldsOffer);
        return await db.Registrations.Where(r => r.Status != RegistrationStatus.Withdrawn && students.Any(s => s.UserId == r.StudentId))
            .Select(r => new ReportEntry(r.StudentId, r.DriveId, r.Drive.CompanyName, r.Drive.RoleTitle, held.Any(h => h.Id == r.Id),
                r.Offer != null ? r.Offer.Status : null, r.Offer != null ? r.Offer.PackageLpa : r.Drive.PackageLpa,
                r.Offer != null ? r.Offer.StipendMonthly : r.Drive.StipendMonthly, r.Offer != null ? r.Offer.JoiningDate : null)).ToListAsync();
    }

    public Task<List<PastYear>> PastYearsAsync() => db.PastYears.AsNoTracking().ToListAsync();

    public Task<List<string>> DepartmentsAsync() =>
        db.Students.Where(s => s.User.IsActive).Select(s => s.Department).Distinct().OrderBy(d => d).ToListAsync();

    public Task<List<int>> YearsAsync() =>
        db.Students.Where(s => s.User.IsActive).Select(s => s.GraduationYear).Distinct().OrderByDescending(y => y).ToListAsync();
}
