using System.Collections;
using System.Globalization;
using CampusFlow.Api.Models;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace CampusFlow.Api.Data;

/// <summary>Who is making the changes in this request.</summary>
public record Actor(int Id, string Name, UserRole Role);

/// <summary>
/// Turns pending changes into activity log lines. It reads them from the change tracker as they are saved,
/// so every page, import and future feature that edits these records is covered without calling anything.
/// </summary>
public static class ActivityTrail
{
    private static readonly (string Property, string Label)[] Marks =
        [(nameof(StudentProfile.Cgpa), "CGPA"), (nameof(StudentProfile.TenthPercent), "10th %"), (nameof(StudentProfile.TwelfthPercent), "12th %"), (nameof(StudentProfile.ActiveBacklogs), "Backlogs")];
    private static readonly (string, string)[] Details =
        [(nameof(StudentProfile.RollNumber), "Roll number"), (nameof(StudentProfile.Department), "Department"), (nameof(StudentProfile.Program), "Program"), (nameof(StudentProfile.GraduationYear), "Graduation year")];
    private static readonly (string, string)[] Account = [(nameof(User.FullName), "Name"), (nameof(User.Email), "Email")];
    private static readonly (string, string)[] Terms =
        [(nameof(Offer.PackageLpa), "Package (LPA)"), (nameof(Offer.StipendMonthly), "Stipend"), (nameof(Offer.Location), "Location"), (nameof(Offer.JoiningDate), "Joining date"), (nameof(Offer.RespondBy), "Reply by"), (nameof(Offer.LetterName), "Letter")];
    private static readonly (string, string)[] DriveRules =
        [(nameof(PlacementDrive.CompanyName), "Company"), (nameof(PlacementDrive.RoleTitle), "Role"), (nameof(PlacementDrive.PackageLpa), "Package (LPA)"), (nameof(PlacementDrive.StipendMonthly), "Stipend"),
         (nameof(PlacementDrive.MinCgpa), "Minimum CGPA"), (nameof(PlacementDrive.MinTenthPercent), "Minimum 10th %"), (nameof(PlacementDrive.MinTwelfthPercent), "Minimum 12th %"), (nameof(PlacementDrive.MaxActiveBacklogs), "Backlogs allowed"),
         (nameof(PlacementDrive.Departments), "Departments"), (nameof(PlacementDrive.GraduationYears), "Graduation years"), (nameof(PlacementDrive.AllowPlacedStudents), "Open to placed students"), (nameof(PlacementDrive.RegistrationDeadline), "Register by")];

    public static async Task<List<ActivityEntry>> CollectAsync(AppDbContext db, CancellationToken ct)
    {
        db.ChangeTracker.DetectChanges();
        var lines = new List<(ActivityArea Area, int? StudentId, string? Subject, string Detail)>();
        foreach (var e in db.ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToList())
        {
            switch (e.Entity)
            {
                case User u when e.State == EntityState.Added:
                    lines.Add((u.Role == UserRole.Student ? ActivityArea.Students : ActivityArea.Accounts, null, Name(u), $"{u.Role} account created"));
                    break;
                case User u when e.State == EntityState.Modified:
                    var account = Changes(e, Account);
                    if (Changed(e, nameof(User.IsActive))) account.Add(u.IsActive ? "Account reactivated" : "Account deactivated");
                    if (account.Count > 0) lines.Add((ActivityArea.Accounts, null, Name(u), string.Join("; ", account)));
                    break;
                case StudentProfile s when e.State == EntityState.Modified:
                    if (Changes(e, Marks) is { Count: > 0 } marks) lines.Add((ActivityArea.Marks, s.UserId, null, string.Join("; ", marks)));
                    var details = Changes(e, Details);
                    // The log says that contact details changed, without keeping the old ones.
                    if (db.Actor?.Role != UserRole.Student && (Changed(e, nameof(s.Phone)) || Changed(e, nameof(s.PersonalEmail)))) details.Add("Contact details changed");
                    if (details.Count > 0) lines.Add((ActivityArea.Students, s.UserId, null, string.Join("; ", details)));
                    break;
                case DriveRegistration r:
                    var drive = await db.Drives.FindAsync([r.DriveId], ct);
                    foreach (var h in r.History.Where(h => db.Entry(h).State == EntityState.Added))
                        lines.Add((ActivityArea.Results, r.StudentId, null, $"{drive?.DisplayName}: {h.Outcome} at {h.StageName}{(h.Note == null ? "" : $" ({h.Note})")}"));
                    if (e.State == EntityState.Modified && Changed(e, nameof(r.Status)) && r.Status == RegistrationStatus.Withdrawn) lines.Add((ActivityArea.Results, r.StudentId, null, $"{drive?.DisplayName}: withdrew"));
                    break;
                case Offer o when o.Registration != null || await db.Registrations.FindAsync([o.RegistrationId], ct) != null:
                    var reg = o.Registration ?? (await db.Registrations.FindAsync([o.RegistrationId], ct))!;
                    var company = (await db.Drives.FindAsync([reg.DriveId], ct))?.CompanyName;
                    // Making an offer again after a declined one also counts as new.
                    if (e.State == EntityState.Added || Changed(e, nameof(o.IssuedAt)))
                        lines.Add((ActivityArea.Offers, reg.StudentId, null, $"{company}: offer made{(o.PackageLpa == null ? "" : $", {Show(o.PackageLpa)} LPA")}"));
                    else if (e.State == EntityState.Modified)
                    {
                        var terms = Changes(e, Terms);
                        if (Changed(e, nameof(o.Status))) terms.Insert(0, $"offer {o.Status.ToString().ToLowerInvariant()}{(o is { Status: OfferStatus.Declined, DeclineReason: { } why } ? $" ({why})" : "")}");
                        if (terms.Count > 0) lines.Add((ActivityArea.Offers, reg.StudentId, null, $"{company}: {string.Join("; ", terms)}"));
                    }
                    break;
                case PlacementDrive d:
                    var rules = e.State == EntityState.Modified ? Changes(e, DriveRules) : [];
                    if (e.State == EntityState.Added) rules.Add("Draft created");
                    if (e.State == EntityState.Deleted) rules.Add("Draft deleted");
                    if (e.State == EntityState.Modified && Changed(e, nameof(d.Status))) rules.Insert(0, $"Changed to {d.Status.ToString().ToLowerInvariant()}");
                    if (rules.Count > 0) lines.Add((ActivityArea.Drives, null, d.DisplayName, string.Join("; ", rules)));
                    break;
            }
        }
        if (lines.Count == 0) return [];

        var names = await NamesAsync(db, lines.Where(l => l.StudentId != null).Select(l => l.StudentId!.Value).Distinct().ToList(), ct);
        return lines.Select(l => Entry(db.Actor, l.Area, l.Subject ?? names.GetValueOrDefault(l.StudentId ?? 0, "Unknown student"), l.Detail)).ToList();
    }

    public static ActivityEntry Entry(Actor? actor, ActivityArea area, string subject, string detail) => new()
    {
        ActorId = actor?.Id, Actor = actor?.Name ?? "CampusFlow", ActorRole = actor?.Role.ToString() ?? "Automatic", Area = area, Subject = Cut(subject, 300), Detail = Cut(detail, 2000)
    };

    public static string Name(User u) => u.Student == null ? $"{u.FullName}, {u.Email}" : $"{u.FullName}, {u.Student.RollNumber}";

    private static async Task<Dictionary<int, string>> NamesAsync(AppDbContext db, List<int> ids, CancellationToken ct)
    {
        var known = db.ChangeTracker.Entries<StudentProfile>().Select(e => e.Entity).Where(s => s.User != null && ids.Contains(s.UserId)).DistinctBy(s => s.UserId).ToDictionary(s => s.UserId, s => Name(s.User));
        var rest = ids.Where(id => !known.ContainsKey(id)).ToList();
        if (rest.Count > 0)
            foreach (var s in await db.Students.Where(s => rest.Contains(s.UserId)).Select(s => new { s.UserId, s.User.FullName, s.RollNumber }).ToListAsync(ct)) known[s.UserId] = $"{s.FullName}, {s.RollNumber}";
        return known;
    }

    private static bool Changed(EntityEntry e, string property) =>
        e.State == EntityState.Modified && e.Property(property) is { IsModified: true } p && Show(p.OriginalValue) != Show(p.CurrentValue);

    private static List<string> Changes(EntityEntry e, (string Property, string Label)[] watched) =>
        watched.Where(w => Changed(e, w.Property)).Select(w =>
        {
            var p = e.Property(w.Property);
            // A mark of 0 means it has not been added.
            string Text(object? v) => watched == Marks && v is 0.0 ? "not added" : Show(v);
            return $"{w.Label}: {Text(p.OriginalValue)} → {Text(p.CurrentValue)}";
        }).ToList();

    private static string Show(object? v) => v switch
    {
        null or "" => "none",
        string s => s,
        bool b => b ? "yes" : "no",
        double d => d.ToString("0.##", CultureInfo.InvariantCulture),
        DateTime t => t.ToString("d MMM yyyy HH:mm 'UTC'", CultureInfo.InvariantCulture),
        DateOnly day => day.ToString("d MMM yyyy", CultureInfo.InvariantCulture),
        IEnumerable list => string.Join(", ", list.Cast<object>()) is { Length: > 0 } text ? text : "any",
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""
    };

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
}
