using System.ComponentModel.DataAnnotations;

namespace CampusFlow.Shared;

/// <summary>Placement figures for one group of students. Packages are in LPA and cover every offer held, not every student.</summary>
public record PlacementRowDto(string Label, int Students, int TookPart, int Placed, int Offers, int Accepted, double? Average, double? Median, double? Highest)
{
    public double Rate => Students == 0 ? 0 : Math.Round(100.0 * Placed / Students, 1);
}

public record CompanyRowDto(int DriveId, string Company, string Role, int Registered, int Offers, int Accepted, double? Highest);

public record PlacementReportDto(
    string College, DateTime GeneratedAt, int? Year, string? Department,
    PlacementRowDto Total, List<PlacementRowDto> ByDepartment, List<PlacementRowDto> ByYear, List<CompanyRowDto> Companies,
    List<LabelValue> Packages, int OffersWithoutPackage, List<int> Years, List<string> Departments, List<YearFigureDto> Trend);

/// <summary>One graduation year, oldest first. ByHand marks figures typed in for years before the college used CampusFlow.</summary>
public record YearFigureDto(int Year, int Students, int Placed, double? Average, double? Highest, bool ByHand)
{
    public double Rate => Students == 0 ? 0 : Math.Round(100.0 * Placed / Students, 1);
}

public class PastYearForm
{
    [Range(2000, 2100, ErrorMessage = "Enter a valid graduation year")] public int Year { get; set; } = DateTime.UtcNow.Year;
    [Range(1, 100_000, ErrorMessage = "Enter the number of students")] public int Students { get; set; }
    [Range(0, 100_000, ErrorMessage = "Enter the number placed")] public int Placed { get; set; }
    [Range(0, 1000, ErrorMessage = "Enter the average package in lakhs per annum")] public double? AveragePackage { get; set; }
    [Range(0, 1000, ErrorMessage = "Enter the highest package in lakhs per annum")] public double? HighestPackage { get; set; }
}
