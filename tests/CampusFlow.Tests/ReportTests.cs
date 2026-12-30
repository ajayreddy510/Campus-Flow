using System.Net.Http.Json;
using CampusFlow.Shared;
using ClosedXML.Excel;

namespace CampusFlow.Tests;

public class ReportTests(TestApp app) : IClassFixture<TestApp>
{
    private const string Url = "/api/v1/admin/reports/placement";

    private async Task<HttpClient> Student(HttpClient staff, string department, int year)
    {
        var form = app.NewStudent(department);
        form.GraduationYear = year;
        return (await app.Student(staff, form)).Client;
    }

    /// <summary>Registers, selects and, when pay is given, makes an offer. Returns the registration.</summary>
    private static async Task<int> Select(HttpClient staff, int drive, HttpClient student, double? lpa = null)
    {
        await student.PostAsync($"/api/v1/drives/{drive}/register", null).Ok();
        var d = await student.Fetch<DriveDetailDto>($"/api/v1/drives/{drive}");
        var reg = d.MyRegistration!.Id;
        await staff.PostAsJsonAsync($"/api/v1/drives/{drive}/stage", new StageUpdateRequest { StageId = d.Stages[1].Id, Outcome = StageOutcome.Selected, RegistrationIds = [reg] }, TestApp.Json).Ok();
        if (lpa != null) await staff.PostAsJsonAsync($"/api/v1/offers/drive/{drive}", new IssueOffersRequest { RegistrationIds = [reg], Offer = new() { PackageLpa = lpa, RespondBy = DateTime.UtcNow.AddDays(3) } }, TestApp.Json).Ok();
        return reg;
    }

    private static Task Reply(HttpClient c, int reg, bool accept) => c.PostAsJsonAsync($"/api/v1/offers/{reg}/reply", new OfferReply { Accept = accept, Version = 1 }).Ok();
    private static Task<int> Open(HttpClient staff, double lpa) => TestApp.OpenDrive(staff, f => (f.Departments, f.GraduationYears, f.AllowPlacedStudents, f.PackageLpa) = ([], [], true, lpa));

    [Fact]
    public async Task Figures_match_by_department_year_and_company()
    {
        var staff = await app.Admin();
        var (a, b, c, idle) = (await Student(staff, "CSE", 2041), await Student(staff, "CSE", 2041), await Student(staff, "ECE", 2041), await Student(staff, "ECE", 2041));
        var older = await Student(staff, "CSE", 2040);
        var (d1, d2) = (await Open(staff, 5), await Open(staff, 20));
        await Reply(a, await Select(staff, d1, a, 6), true);
        await Select(staff, d2, a, 20);
        await Select(staff, d1, b); // selected with no offer yet, so the drive's 5 LPA counts
        await Reply(c, await Select(staff, d1, c, 50), false); // declined, so neither placed nor counted
        await Select(staff, d1, older, 9);

        var r = await staff.Fetch<PlacementReportDto>($"{Url}?year=2041");
        Assert.Equal(new PlacementRowDto("Total", 4, 3, 2, 3, 1, 10.3, 6, 20), r.Total);
        Assert.Equal(50, r.Total.Rate);
        Assert.Equal([new("CSE", 2, 2, 2, 3, 1, 10.3, 6, 20), new("ECE", 2, 1, 0, 0, 0, null, null, null)], r.ByDepartment);
        Assert.Equal("2041", Assert.Single(r.ByYear).Label);
        Assert.Equal((3, 2, 1, 6d), r.Companies.Where(x => x.DriveId == d1).Select(x => (x.Registered, x.Offers, x.Accepted, x.Highest!.Value)).Single());
        Assert.Equal([0, 0, 2, 0, 1], r.Packages.Select(p => (int)p.Value));

        // The overview must tell the same story.
        var o = await staff.Fetch<AnalyticsDto>("/api/v1/admin/analytics?year=2041");
        Assert.Equal((r.Total.Students, r.Total.Placed, r.Total.Offers, r.Total.Accepted, r.Total.Average, r.Total.Highest), (o.Students, o.Placed, o.Offers, o.OffersAccepted, o.AveragePackage, o.HighestPackage));

        Assert.Equal(2, (await staff.Fetch<PlacementReportDto>($"{Url}?year=2041&department=ECE")).Total.Students);
        Assert.Equal(["2041", "2040"], (await staff.Fetch<PlacementReportDto>($"{Url}?department=CSE")).ByYear.Take(2).Select(y => y.Label));
        Assert.Equal(0, (await staff.Fetch<PlacementReportDto>($"{Url}?year=1999")).Total.Students);
        await idle.GetAsync(Url).Fails(403);
        await idle.GetAsync($"{Url}/export").Fails(403);
    }

    [Fact]
    public async Task Workbook_lists_every_student_and_offer()
    {
        var staff = await app.Admin();
        var (a, b) = (await Student(staff, "AI & DS", 2042), await Student(staff, "AI & DS", 2042));
        await Reply(a, await Select(staff, await Open(staff, 7), a, 7.5), true);
        await Select(staff, await Open(staff, 30), a, 30);

        var res = await staff.GetAsync($"{Url}/export?year=2042&department={Uri.EscapeDataString("AI & DS")}");
        Assert.Equal("placement-report-2042-AI---DS.xlsx", res.Content.Headers.ContentDisposition!.FileName);
        using var book = new XLWorkbook(await res.Content.ReadAsStreamAsync());
        Assert.Equal(["Summary", "Departments", "Years", "Year by year", "Companies", "Students", "Offers"], book.Worksheets.Select(w => w.Name));
        var students = book.Worksheet("Students").RowsUsed().Skip(1).Select(x => (x.Cell(8).GetString(), x.Cell(9).GetDouble(), x.Cell(11).GetString())).ToList();
        // The accepted 7.5 stands for the student, not the higher open offer.
        Assert.Equal([("Yes", 2d, "7.5"), ("No", 0d, "")], students);
        Assert.Equal(["Accepted", "Offered"], book.Worksheet("Offers").RowsUsed().Skip(1).Select(x => x.Cell(7).GetString()).Order());
        await staff.GetAsync($"{Url}/export?year=1999").Ok();
        GC.KeepAlive(b);
    }
}
