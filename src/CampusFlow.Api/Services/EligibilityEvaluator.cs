using CampusFlow.Api.Models;
using CampusFlow.Shared;

namespace CampusFlow.Api.Services;

/// <summary>A student's offers from other drives, with the college's rule on applying again.</summary>
public readonly record struct OfferStanding(bool Placed, double? BestLpa, PlacementPolicy Policy)
{
    public static OfferStanding For(IEnumerable<HeldOffer> held, int driveId, PlacementPolicy policy)
    {
        var others = held.Where(o => o.DriveId != driveId).ToList();
        return new(others.Count > 0, others.Max(o => o.Lpa), policy);
    }

    /// <summary>The package a drive must offer for this student to apply. An offer with no yearly package sets no limit of its own.</summary>
    private double Needed => Math.Max(Policy.HigherPackageLpa ?? 0, Policy.IncreasePercent is { } p && BestLpa is { } best ? Math.Round(best * (1 + p / 100), 2) : 0);

    public bool Allows(PlacementDrive d) => !Placed || d.AllowPlacedStudents || Policy.IsSet && d.PackageLpa > 0 && d.PackageLpa >= Needed;

    public string Needs => !Policy.IsSet || !Placed ? "No existing offer" : Needed > 0 ? $"No existing offer, or a package of {Needed:0.##} LPA or more here" : "No existing offer, or a yearly package here";
    public string Has => !Placed ? "Not placed" : BestLpa == null ? "Already placed" : $"Offer of {BestLpa:0.##} LPA";
}

/// <summary>The single place that decides whether a student may register for a drive, and explains why.</summary>
public static class EligibilityEvaluator
{
    private record Rule(string Name, Func<PlacementDrive, OfferStanding, string> Needs, Func<StudentProfile, OfferStanding, string> Has, Func<PlacementDrive, StudentProfile, OfferStanding, bool> Passes);

    private static string Mark(double value, string unit) => value == 0 ? "Not added yet" : $"{value:0.##}{unit}";

    private static readonly Rule[] Rules =
    [
        new("Department", (d, _) => d.Departments.Count == 0 ? "Any" : string.Join(", ", d.Departments), (s, _) => s.Department,
            (d, s, _) => d.Departments.Count == 0 || d.Departments.Contains(s.Department, StringComparer.OrdinalIgnoreCase)),
        new("Graduation year", (d, _) => d.GraduationYears.Count == 0 ? "Any" : string.Join(", ", d.GraduationYears), (s, _) => s.GraduationYear.ToString(),
            (d, s, _) => d.GraduationYears.Count == 0 || d.GraduationYears.Contains(s.GraduationYear)),
        new("CGPA", (d, _) => $"{d.MinCgpa:0.##} or above", (s, _) => Mark(s.Cgpa, ""), (d, s, _) => s.Cgpa >= d.MinCgpa),
        new("10th percentage", (d, _) => $"{d.MinTenthPercent:0.##}% or above", (s, _) => Mark(s.TenthPercent, "%"), (d, s, _) => s.TenthPercent >= d.MinTenthPercent),
        new("12th / diploma percentage", (d, _) => $"{d.MinTwelfthPercent:0.##}% or above", (s, _) => Mark(s.TwelfthPercent, "%"), (d, s, _) => s.TwelfthPercent >= d.MinTwelfthPercent),
        new("Active backlogs", (d, _) => d.MaxActiveBacklogs == 0 ? "None" : $"At most {d.MaxActiveBacklogs}", (s, _) => s.ActiveBacklogs.ToString(), (d, s, _) => s.ActiveBacklogs <= d.MaxActiveBacklogs),
        new("Placement status", (_, o) => o.Needs, (_, o) => o.Has, (d, _, o) => o.Allows(d))
    ];

    /// <summary>The answer alone, for going through every student at once.</summary>
    public static bool IsEligible(PlacementDrive drive, StudentProfile s, OfferStanding offers)
    {
        foreach (var rule in Rules) if (!rule.Passes(drive, s, offers)) return false;
        return true;
    }

    public static EligibilityResult Evaluate(PlacementDrive drive, StudentProfile s, OfferStanding offers)
    {
        // Placement status is not mentioned on drives that welcome placed students.
        var checks = Rules.Where(r => r.Name != "Placement status" || !drive.AllowPlacedStudents)
            .Select(r => new EligibilityCheck(r.Name, r.Needs(drive, offers), r.Has(s, offers), r.Passes(drive, s, offers))).ToList();
        return new EligibilityResult(checks.All(c => c.Passed), checks);
    }
}
