using CampusFlow.Api.Models;
using CampusFlow.Shared;

namespace CampusFlow.Api.Services;

/// <summary>The single place that decides whether a student may register for a drive, and explains why.</summary>
public static class EligibilityEvaluator
{
    private record Rule(string Name, Func<PlacementDrive, string> Needs, Func<StudentProfile, bool, string> Has, Func<PlacementDrive, StudentProfile, bool, bool> Passes);

    private static string Mark(double value, string unit) => value == 0 ? "Not added yet" : $"{value:0.##}{unit}";

    private static readonly Rule[] Rules =
    [
        new("Department", d => d.Departments.Count == 0 ? "Any" : string.Join(", ", d.Departments), (s, _) => s.Department,
            (d, s, _) => d.Departments.Count == 0 || d.Departments.Contains(s.Department, StringComparer.OrdinalIgnoreCase)),
        new("Graduation year", d => d.GraduationYears.Count == 0 ? "Any" : string.Join(", ", d.GraduationYears), (s, _) => s.GraduationYear.ToString(),
            (d, s, _) => d.GraduationYears.Count == 0 || d.GraduationYears.Contains(s.GraduationYear)),
        new("CGPA", d => $"{d.MinCgpa:0.##} or above", (s, _) => Mark(s.Cgpa, ""), (d, s, _) => s.Cgpa >= d.MinCgpa),
        new("10th percentage", d => $"{d.MinTenthPercent:0.##}% or above", (s, _) => Mark(s.TenthPercent, "%"), (d, s, _) => s.TenthPercent >= d.MinTenthPercent),
        new("12th / diploma percentage", d => $"{d.MinTwelfthPercent:0.##}% or above", (s, _) => Mark(s.TwelfthPercent, "%"), (d, s, _) => s.TwelfthPercent >= d.MinTwelfthPercent),
        new("Active backlogs", d => d.MaxActiveBacklogs == 0 ? "None" : $"At most {d.MaxActiveBacklogs}", (s, _) => s.ActiveBacklogs.ToString(), (d, s, _) => s.ActiveBacklogs <= d.MaxActiveBacklogs),
        new("Placement status", _ => "No existing offer", (_, placed) => placed ? "Already placed" : "Not placed", (d, _, placed) => d.AllowPlacedStudents || !placed)
    ];

    /// <summary>The answer alone, for going through every student at once.</summary>
    public static bool IsEligible(PlacementDrive drive, StudentProfile s, bool placedElsewhere)
    {
        foreach (var rule in Rules) if (!rule.Passes(drive, s, placedElsewhere)) return false;
        return true;
    }

    public static EligibilityResult Evaluate(PlacementDrive drive, StudentProfile s, bool placedElsewhere)
    {
        // Placement status is not mentioned on drives that welcome placed students.
        var checks = Rules.Where(r => r.Name != "Placement status" || !drive.AllowPlacedStudents)
            .Select(r => new EligibilityCheck(r.Name, r.Needs(drive), r.Has(s, placedElsewhere), r.Passes(drive, s, placedElsewhere))).ToList();
        return new EligibilityResult(checks.All(c => c.Passed), checks);
    }
}
