using System.Globalization;
using CampusFlow.Api.Core;
using CampusFlow.Api.Models;
using CampusFlow.Api.Repositories;
using CampusFlow.Shared;

namespace CampusFlow.Api.Services;

/// <summary>Placement figures by department, year and company, on screen and as a workbook.</summary>
public class ReportService(ReportRepository reports, AppOptions options)
{
    /// <summary>Each band starts at its lower limit, so 5 LPA counts under "5 to 8".</summary>
    private static readonly (string Label, double From, double To)[] Bands =
        [("Under 3 LPA", 0, 3), ("3 to 5 LPA", 3, 5), ("5 to 8 LPA", 5, 8), ("8 to 12 LPA", 8, 12), ("12 LPA and above", 12, double.MaxValue)];

    public async Task<PlacementReportDto> BuildAsync(int? year, string? department)
    {
        department = string.IsNullOrWhiteSpace(department) ? null : department.Trim();
        return Build(await reports.StudentsAsync(year, department), await reports.EntriesAsync(year, department), year, department, await reports.YearsAsync(), await reports.DepartmentsAsync(), await reports.PastYearsAsync());
    }

    private PlacementReportDto Build(List<ReportStudent> students, List<ReportEntry> entries, int? year, string? department, List<int> years, List<string> departments, List<PastYear> past)
    {
        var byStudent = entries.ToLookup(e => e.StudentId);
        PlacementRowDto Row(string label, IReadOnlyCollection<ReportStudent> group)
        {
            var offers = group.SelectMany(s => byStudent[s.Id]).Where(e => e.HoldsOffer).ToList();
            var pay = offers.Where(o => o.PackageLpa != null).Select(o => o.PackageLpa!.Value).Order().ToList();
            return new(label, group.Count, group.Count(s => byStudent[s.Id].Any()), offers.Select(o => o.StudentId).Distinct().Count(), offers.Count, offers.Count(o => o.Accepted),
                pay.Count == 0 ? null : Math.Round(pay.Average(), 1), pay.Count == 0 ? null : Math.Round((pay[(pay.Count - 1) / 2] + pay[pay.Count / 2]) / 2, 2), pay.Count == 0 ? null : pay[^1]);
        }
        var held = entries.Where(e => e.HoldsOffer).ToList();
        var byYear = students.GroupBy(s => s.Year).OrderByDescending(g => g.Key).Select(g => Row(g.Key.ToString(CultureInfo.InvariantCulture), [.. g])).ToList();
        // Typed-in figures cover the whole college, so they only join the comparison when nothing is filtered out.
        var trend = year != null ? [] : byYear.Select(r => new YearFigureDto(int.Parse(r.Label, CultureInfo.InvariantCulture), r.Students, r.Placed, r.Average, r.Highest, false)).ToList();
        if (year == null && department == null) trend.AddRange(past.Where(p => trend.All(t => t.Year != p.Year)).Select(p => new YearFigureDto(p.Year, p.Students, p.Placed, p.AveragePackage, p.HighestPackage, true)).ToList());
        return new(options.CollegeName, DateTime.UtcNow, year, department, Row("Total", students),
            students.GroupBy(s => s.Department).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => Row(g.Key, [.. g])).ToList(),
            byYear,
            entries.GroupBy(e => (e.DriveId, e.Company, e.Role))
                .Select(g => new CompanyRowDto(g.Key.DriveId, g.Key.Company, g.Key.Role, g.Count(), g.Count(e => e.HoldsOffer), g.Count(e => e.Accepted), g.Where(e => e.HoldsOffer).Max(e => e.PackageLpa)))
                .OrderByDescending(c => c.Offers).ThenByDescending(c => c.Highest).ThenBy(c => c.Company, StringComparer.Ordinal).ToList(),
            Bands.Select(b => new LabelValue(b.Label, held.Count(e => e.PackageLpa >= b.From && e.PackageLpa < b.To))).ToList(),
            held.Count(e => e.PackageLpa == null), years, departments, trend.OrderBy(t => t.Year).ToList());
    }

    public async Task<(byte[] Content, string Name)> ExportAsync(int? year, string? department)
    {
        department = string.IsNullOrWhiteSpace(department) ? null : department.Trim();
        var students = await reports.StudentsAsync(year, department);
        var entries = await reports.EntriesAsync(year, department);
        var r = Build(students, entries, year, department, [], [], await reports.PastYearsAsync());
        var byStudent = entries.ToLookup(e => e.StudentId);
        var names = students.ToDictionary(s => s.Id);

        string[] figures = ["Students", "Took part", "Placed", "Placed %", "Offers held", "Accepted", "Average LPA", "Median LPA", "Highest LPA"];
        static object?[] Cells(PlacementRowDto x) => [x.Label, x.Students, x.TookPart, x.Placed, x.Rate, x.Offers, x.Accepted, x.Average, x.Median, x.Highest];

        var content = TabularFile.ToXlsx(
            new("Summary", ["Measure", "Value"],
            [
                ["College", r.College], ["Class of", year?.ToString(CultureInfo.InvariantCulture) ?? "All years"], ["Department", department ?? "All departments"], ["Generated", options.FormatLocal(r.GeneratedAt)],
                ["Students", r.Total.Students], ["Took part in a drive", r.Total.TookPart], ["Placed", r.Total.Placed], ["Placed %", r.Total.Rate], ["Offers held", r.Total.Offers], ["Offers accepted", r.Total.Accepted],
                ["Average package (LPA)", r.Total.Average], ["Median package (LPA)", r.Total.Median], ["Highest package (LPA)", r.Total.Highest],
                .. r.Packages.Select(p => new object?[] { $"Offers of {p.Label[..1].ToLowerInvariant()}{p.Label[1..]}", p.Value }), ["Offers with no package set", r.OffersWithoutPackage]
            ]),
            new("Departments", ["Department", .. figures], r.ByDepartment.Append(r.Total).Select(Cells)),
            new("Years", ["Class of", .. figures], r.ByYear.Append(r.Total).Select(Cells)),
            new("Year by year", ["Class of", "Students", "Placed", "Placed %", "Average LPA", "Highest LPA", "Source"], r.Trend.Select(t => new object?[] { t.Year, t.Students, t.Placed, t.Rate, t.Average, t.Highest, t.ByHand ? "Typed in" : "This site" })),
            new("Companies", ["Company", "Role", "Registered", "Offers held", "Accepted", "Highest LPA"], r.Companies.Select(c => new object?[] { c.Company, c.Role, c.Registered, c.Offers, c.Accepted, c.Highest })),
            new("Students", ["Roll number", "Name", "Email", "Department", "Class of", "CGPA", "Drives", "Placed", "Offers held", "Company", "Package (LPA)"], students.Select(s =>
            {
                var mine = byStudent[s.Id].ToList();
                // The accepted offer, or else the best one, stands for the student.
                var best = mine.Where(e => e.HoldsOffer).OrderByDescending(e => e.Accepted).ThenByDescending(e => e.PackageLpa).FirstOrDefault();
                return new object?[] { s.RollNumber, s.Name, s.Email, s.Department, s.Year, s.Cgpa, mine.Count, best == null ? "No" : "Yes", mine.Count(e => e.HoldsOffer), best?.Company ?? "", best?.PackageLpa };
            })),
            new("Offers", ["Roll number", "Name", "Department", "Class of", "Company", "Role", "Status", "Package (LPA)", "Stipend per month", "Joining date"],
                entries.Where(e => e.HoldsOffer).OrderBy(e => names[e.StudentId].RollNumber, StringComparer.Ordinal).ThenBy(e => e.Company, StringComparer.Ordinal).Select(e =>
                {
                    var s = names[e.StudentId];
                    return new object?[] { s.RollNumber, s.Name, s.Department, s.Year, e.Company, e.Role, e.Offer?.ToString() ?? "Selected", e.PackageLpa, e.Stipend, e.JoiningDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "" };
                })));
        var scope = string.Concat($"{year?.ToString(CultureInfo.InvariantCulture) ?? "all-years"}{(department == null ? "" : "-" + department)}".Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-'));
        return (content, $"placement-report-{scope}.xlsx");
    }
}
