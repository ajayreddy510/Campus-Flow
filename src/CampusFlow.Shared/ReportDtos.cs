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
    List<LabelValue> Packages, int OffersWithoutPackage, List<int> Years, List<string> Departments);
