using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Repositories;

public class OfferRepository(AppDbContext db)
{
    private IQueryable<Offer> Full => db.Offers.Include(o => o.Registration).ThenInclude(r => r.Drive).Include(o => o.Registration).ThenInclude(r => r.Student).ThenInclude(s => s.User);

    public Task<Offer?> FindAsync(int registrationId) => Full.FirstOrDefaultAsync(o => o.RegistrationId == registrationId);

    public Task<List<Offer>> ForStudentAsync(int studentId) =>
        Full.Where(o => o.Registration.StudentId == studentId).OrderByDescending(o => o.IssuedAt).AsNoTracking().ToListAsync();

    public Task<Offer?> AcceptedElsewhereAsync(int studentId, int registrationId) =>
        Full.AsNoTracking().FirstOrDefaultAsync(o => o.Registration.StudentId == studentId && o.RegistrationId != registrationId && o.Status == OfferStatus.Accepted);

    public Task<bool> AnyLiveAsync(int driveId) =>
        db.Offers.AnyAsync(o => o.Registration.DriveId == driveId && (o.Status == OfferStatus.Offered || o.Status == OfferStatus.Accepted));

    public Task<List<Offer>> DueForReminderAsync(DateTime now, DateTime until) =>
        Full.Where(o => o.Status == OfferStatus.Offered && !o.ReminderSent && o.RespondBy > now && o.RespondBy <= until).ToListAsync();
}
