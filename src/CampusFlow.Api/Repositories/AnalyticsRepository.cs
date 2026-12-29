using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Repositories;

public record OfferRow(int StudentId, double? PackageLpa, bool Accepted);

public class AnalyticsRepository(AppDbContext db)
{
    public Task<List<int>> GraduationYearsAsync() =>
        db.Students.Select(s => s.GraduationYear).Distinct().OrderByDescending(y => y).ToListAsync();

    public Task<Dictionary<string, int>> StudentsByDepartmentAsync(int? year) =>
        db.Students.Where(s => s.User.IsActive && (year == null || s.GraduationYear == year))
            .GroupBy(s => s.Department).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);

    public Task<Dictionary<string, int>> PlacedByDepartmentAsync(int? year)
    {
        var held = db.Registrations.Where(DriveRegistration.HoldsOffer);
        return db.Students.Where(s => s.User.IsActive && (year == null || s.GraduationYear == year)
                && held.Any(r => r.StudentId == s.UserId))
            .GroupBy(s => s.Department).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
    }

    public Task<int> ActivatedAsync(int? year) =>
        db.Students.CountAsync(s => s.User.IsActive && s.User.ActivatedAt != null && (year == null || s.GraduationYear == year));

    public Task<List<OfferRow>> OffersAsync(int? year) =>
        db.Registrations.Where(DriveRegistration.HoldsOffer).Where(r => r.Student.User.IsActive && (year == null || r.Student.GraduationYear == year))
            .Select(r => new OfferRow(r.StudentId, r.Offer != null ? r.Offer.PackageLpa : r.Drive.PackageLpa, r.Offer != null && r.Offer.Status == OfferStatus.Accepted)).ToListAsync();

    public async Task<Dictionary<RegistrationStatus, int>> RegistrationsByStatusAsync(int? year) =>
        await db.Registrations.Where(r => year == null || r.Student.GraduationYear == year)
            .GroupBy(r => r.Status).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);

    public async Task<Dictionary<int, int>> SelectedByDriveAsync() =>
        await db.Registrations.Where(r => r.Status == RegistrationStatus.Selected)
            .GroupBy(r => r.DriveId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);

    public async Task<List<LabelValue>> AssessmentParticipationAsync(int? year) =>
        (await db.Assessments.Where(a => a.Status != AssessmentStatus.Draft).OrderByDescending(a => a.CreatedAt).Take(6)
            .Select(a => new { a.Title, Count = a.Attempts.Where(t => year == null || t.Student.GraduationYear == year).Select(t => t.StudentId).Distinct().Count() })
            .ToListAsync()).Select(a => new LabelValue(a.Title, a.Count)).ToList();
}
