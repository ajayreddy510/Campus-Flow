using CampusFlow.Api.Core;
using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Api.Repositories;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Services;

/// <summary>The admin's placement rules, activity log and figures for earlier years.</summary>
public class SetupService(AppDbContext db, UserRepository users)
{
    public async Task<PlacementRulesForm> RulesAsync()
    {
        var p = await users.PolicyAsync();
        return new() { HigherPackageLpa = p.HigherPackageLpa, IncreasePercent = p.IncreasePercent };
    }

    public async Task SaveRulesAsync(PlacementRulesForm f)
    {
        var p = await db.Policies.FirstOrDefaultAsync();
        if (p == null) db.Policies.Add(p = new PlacementPolicy());
        if ((p.HigherPackageLpa, p.IncreasePercent) == (f.HigherPackageLpa, f.IncreasePercent)) return;
        (p.HigherPackageLpa, p.IncreasePercent) = (f.HigherPackageLpa, f.IncreasePercent);
        List<string> parts = [];
        if (p.HigherPackageLpa is { } lpa) parts.Add($"{lpa:0.##} LPA or more");
        if (p.IncreasePercent is { } more) parts.Add($"at least {more:0.##}% above their best offer");
        db.Log(ActivityArea.Settings, "Placement rules", parts.Count == 0 ? "Students with an offer cannot apply again" : $"Students with an offer can apply for drives paying {string.Join(" and ", parts)}");
        await db.SaveChangesAsync();
    }

    public async Task<PagedResult<ActivityDto>> ActivityAsync(string? search, ActivityArea? area, int page)
    {
        const int size = 50;
        page = Math.Max(1, page);
        var q = db.Activity.AsNoTracking();
        if (area != null) q = q.Where(a => a.Area == area);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            q = q.Where(a => a.Subject.ToLower().Contains(term) || a.Actor.ToLower().Contains(term) || a.Detail.ToLower().Contains(term));
        }
        var total = await q.CountAsync();
        return new((await q.OrderByDescending(a => a.Id).Skip((page - 1) * size).Take(size).ToListAsync())
            .Select(a => new ActivityDto(a.Id, a.At, a.Actor, a.ActorRole, a.Area, a.Subject, a.Detail)).ToList(), total, page, size);
    }

    public async Task SavePastYearAsync(PastYearForm f)
    {
        if (f.Placed > f.Students) throw ApiException.BadRequest("More students are placed than there were.");
        if (f.AveragePackage > f.HighestPackage) throw ApiException.BadRequest("The average package is above the highest.");
        if (await db.Students.AnyAsync(s => s.User.IsActive && s.GraduationYear == f.Year)) throw ApiException.Conflict($"The class of {f.Year} is on this site, so its figures come from the records here.");
        var y = await db.PastYears.FindAsync(f.Year);
        if (y == null) db.PastYears.Add(y = new PastYear { Year = f.Year });
        (y.Students, y.Placed, y.AveragePackage, y.HighestPackage) = (f.Students, f.Placed, f.AveragePackage, f.HighestPackage);
        db.Log(ActivityArea.Settings, $"Class of {f.Year}", $"Earlier figures entered: {f.Placed} of {f.Students} placed");
        await db.SaveChangesAsync();
    }

    public async Task DeletePastYearAsync(int year)
    {
        db.PastYears.Remove(await db.PastYears.FindAsync(year) ?? throw ApiException.NotFound("Year"));
        db.Log(ActivityArea.Settings, $"Class of {year}", "Earlier figures removed");
        await db.SaveChangesAsync();
    }
}
