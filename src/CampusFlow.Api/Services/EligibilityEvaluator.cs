using CampusFlow.Api.Models;
using CampusFlow.Shared;

namespace CampusFlow.Api.Services;

/// <summary>The single place that decides whether a student may register for a drive, and explains why.</summary>
public static class EligibilityEvaluator
{
    public static EligibilityResult Evaluate(PlacementDrive drive, StudentProfile s, bool placedElsewhere)
    {
        var checks = new List<EligibilityCheck>
        {
            new("Department", drive.Departments.Count == 0 ? "Any" : string.Join(", ", drive.Departments), s.Department,
                drive.Departments.Count == 0 || drive.Departments.Contains(s.Department, StringComparer.OrdinalIgnoreCase)),
            new("Graduation year", drive.GraduationYears.Count == 0 ? "Any" : string.Join(", ", drive.GraduationYears), s.GraduationYear.ToString(),
                drive.GraduationYears.Count == 0 || drive.GraduationYears.Contains(s.GraduationYear)),
            new("CGPA", $"{drive.MinCgpa:0.##} or above", $"{s.Cgpa:0.##}", s.Cgpa >= drive.MinCgpa),
            new("10th percentage", $"{drive.MinTenthPercent:0.##}% or above", $"{s.TenthPercent:0.##}%", s.TenthPercent >= drive.MinTenthPercent),
            new("12th / diploma percentage", $"{drive.MinTwelfthPercent:0.##}% or above", $"{s.TwelfthPercent:0.##}%", s.TwelfthPercent >= drive.MinTwelfthPercent),
            new("Active backlogs", drive.MaxActiveBacklogs == 0 ? "None" : $"At most {drive.MaxActiveBacklogs}", s.ActiveBacklogs.ToString(), s.ActiveBacklogs <= drive.MaxActiveBacklogs)
        };
        if (!drive.AllowPlacedStudents)
            checks.Add(new("Placement status", "No existing offer", placedElsewhere ? "Already placed" : "Not placed", !placedElsewhere));
        return new EligibilityResult(checks.All(c => c.Passed), checks);
    }
}
