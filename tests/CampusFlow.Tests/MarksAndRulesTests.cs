using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CampusFlow.Api.Core;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace CampusFlow.Tests;

public class MarksTests(TestApp app) : IClassFixture<TestApp>
{
    private static readonly byte[] Pdf = "%PDF-1.4 marks"u8.ToArray();

    private static Task<HttpResponseMessage> Send(HttpClient c, double cgpa, byte[]? file, string name = "marks.pdf")
    {
        var body = new MultipartFormDataContent { { new StringContent(cgpa.ToString(CultureInfo.InvariantCulture)), "Cgpa" }, { new StringContent("91.5"), "TenthPercent" }, { new StringContent("88"), "TwelfthPercent" }, { new StringContent("1"), "ActiveBacklogs" } };
        if (file != null) body.Add(new ByteArrayContent(file), "file", name);
        return c.PostAsync("/api/v1/me/marks", body);
    }

    private static async Task<MarksReviewDto?> Waiting(HttpClient staff, string roll) => (await staff.Fetch<PagedResult<MarksReviewDto>>($"/api/v1/admin/marks?search={roll}")).Items.SingleOrDefault();
    private static Task<HttpResponseMessage> Decide(HttpClient staff, MarksReviewDto m, bool approve, string? reason = null) =>
        staff.PostAsJsonAsync($"/api/v1/admin/marks/{m.StudentId}", new MarksDecision { Approve = approve, Reason = reason, Version = m.Version });

    [Fact]
    public async Task Marks_count_only_once_an_officer_approves_them()
    {
        var staff = await app.Admin();
        var form = app.NewStudent(cgpa: 0);
        (form.TenthPercent, form.TwelfthPercent) = (0, 0);
        var (student, id, _) = await app.Student(staff, form);
        var drive = await TestApp.OpenDrive(staff, f => f.MaxActiveBacklogs = 1);
        async Task<bool> Eligible() => (await student.Fetch<DriveDetailDto>($"/api/v1/drives/{drive}")).Eligibility!.Eligible;
        Assert.True((await student.Fetch<StudentDashboardDto>("/api/v1/me/dashboard")).MarksMissing);

        await Send(student, 8.2, null).Fails(400);
        await Send(student, 11, Pdf).Fails(400);
        await Send(student, 8.2, "MZ program"u8.ToArray(), "marks.pdf").Fails(400);
        await Send(student, 9.9, Pdf).Ok();
        var first = (await Waiting(staff, form.RollNumber))!;
        Assert.False(await Eligible());

        // The student corrects it while the officer is looking, so the old view cannot be approved.
        await Send(student, 8.2, null).Ok();
        await Decide(staff, first, true).Fails(409);
        var second = (await Waiting(staff, form.RollNumber))!;
        Assert.Equal((8.2, 0.0, "application/pdf"), (second.Sent.Cgpa, second.Current.Cgpa, second.ContentType));

        await Decide(staff, second, false).Fails(400);
        await Decide(staff, second, false, "The 12th marksheet is missing").Ok();
        var mine = (await student.Fetch<StudentProfileDto>("/api/v1/me/profile")).Marks!;
        Assert.Equal((MarksStatus.Returned, "The 12th marksheet is missing"), (mine.Status, mine.Reason));
        Assert.Null(await Waiting(staff, form.RollNumber));

        await Send(student, 8.2, [0xFF, 0xD8, 0xFF, 1, 2], "photo.jpg").Ok();
        var third = (await Waiting(staff, form.RollNumber))!;
        Assert.Equal("image/jpeg", (await staff.GetAsync($"/api/v1/admin/marks/{id}/file")).Content.Headers.ContentType!.MediaType);
        await Decide(staff, third, true).Ok();
        await Decide(staff, third, true).Fails(409);
        Assert.True(await Eligible());
        var saved = (await student.Fetch<StudentProfileDto>("/api/v1/me/profile")).Academic;
        Assert.Equal((8.2, 91.5, 88.0, 1), (saved.Cgpa, saved.TenthPercent, saved.TwelfthPercent, saved.ActiveBacklogs));
        await staff.GetAsync($"/api/v1/admin/marks/{id}/file").Fails(404); // Not kept after approval.

        var log = (await staff.Fetch<PagedResult<ActivityDto>>($"/api/v1/admin/activity?area=Marks&search={form.RollNumber}")).Items;
        Assert.Contains(log, l => l.Detail.Contains("CGPA: not added → 8.2") && l.Actor == "Placement Admin");
        Assert.Contains(log, l => l.Detail.StartsWith("Sent for checking") && l.Actor == form.FullName);
    }

    [Fact]
    public async Task Students_cannot_see_or_decide_each_others_marks()
    {
        var staff = await app.Admin();
        var (a, id, _) = await app.Student(staff);
        var (b, _, _) = await app.Student(staff);
        await Send(a, 9, Pdf).Ok();
        await b.GetAsync("/api/v1/me/marks/file").Fails(404);
        foreach (var url in new[] { "marks", $"marks/{id}/file", "sign-ins", "activity", "rules" }) await b.GetAsync($"/api/v1/admin/{url}").Fails(403);
        await b.PostAsJsonAsync($"/api/v1/admin/marks/{id}", new MarksDecision { Approve = true, Version = 1 }).Fails(403);
    }

    [Fact]
    public async Task Sign_in_progress_counts_and_lists_those_still_missing()
    {
        var staff = await app.Admin();
        await app.Student(staff, app.NewStudent("CIVIL"));
        var absent = app.NewStudent("CIVIL", cgpa: 0);
        await staff.PostAsJsonAsync("/api/v1/admin/students", absent).Ok();
        var row = (await staff.Fetch<SignInProgressDto>("/api/v1/admin/sign-ins?year=2027")).Departments.Single(d => d.Department == "CIVIL");
        Assert.Equal((2, 1, 1), (row.Students, row.SignedIn, row.WithMarks));
        async Task<List<string>> Rolls(string status) => (await staff.Fetch<PagedResult<StudentAccountDto>>($"/api/v1/admin/students?department=CIVIL&status={status}")).Items.Select(s => s.Academic.RollNumber).ToList();
        Assert.Equal([absent.RollNumber], await Rolls("waiting"));
        Assert.Equal([absent.RollNumber], await Rolls("no-marks"));
        Assert.DoesNotContain(absent.RollNumber, await Rolls("active"));
        var file = await staff.GetByteArrayAsync("/api/v1/admin/sign-ins/export");
        using var book = new ClosedXML.Excel.XLWorkbook(new MemoryStream(file));
        Assert.Contains(absent.RollNumber, book.Worksheet(1).Column(2).CellsUsed().Select(c => c.GetString()));
    }
}

public class RulesTests(TestApp app) : IClassFixture<TestApp>
{
    [Fact]
    public async Task Placed_students_can_apply_again_only_as_the_rules_allow()
    {
        var admin = await app.Admin();
        var (student, id, _) = await app.Student(admin, app.NewStudent("CSE"));
        var first = await TestApp.OpenDrive(admin, f => f.PackageLpa = 10);
        var better = await TestApp.OpenDrive(admin, f => (f.CompanyName, f.PackageLpa) = ("Better", 14));
        var similar = await TestApp.OpenDrive(admin, f => (f.CompanyName, f.PackageLpa) = ("Similar", 11));
        var unpaid = await TestApp.OpenDrive(admin, f => (f.CompanyName, f.PackageLpa) = ("Undisclosed", null));
        await student.PostAsync($"/api/v1/drives/{first}/register", null).Ok();
        var stage = (await admin.Fetch<DriveDetailDto>($"/api/v1/drives/{first}")).Stages[0].Id;
        var reg = (await admin.Fetch<List<CandidateDto>>($"/api/v1/drives/{first}/candidates")).Single().RegistrationId;
        await admin.PostAsJsonAsync($"/api/v1/drives/{first}/stage", new { registrationIds = new[] { reg }, stageId = stage, outcome = "Selected" }).Ok();

        async Task Expect(params int[] open)
        {
            var list = await student.Fetch<List<DriveSummaryDto>>("/api/v1/drives");
            Assert.Equal(open.Order(), list.Where(d => d.Id != first && d.Eligible == true).Select(d => d.Id).Order());
            foreach (var d in new[] { better, similar, unpaid })
            {
                // The page, the officer's list and the overview must all agree.
                Assert.Equal(open.Contains(d), (await student.Fetch<DriveDetailDto>($"/api/v1/drives/{d}")).Eligibility!.Eligible);
                Assert.Equal(open.Contains(d) ? 1 : 0, (await admin.Fetch<AssuranceDto>($"/api/v1/drives/{d}/assurance")).Eligible);
            }
            Assert.Equal(open.Length, (await admin.Fetch<AnalyticsDto>("/api/v1/admin/analytics")).Drives.Where(d => d.DriveId != first).Sum(d => d.Eligible));
        }
        Task Rules(double? lpa, double? more) => admin.PutAsJsonAsync("/api/v1/admin/rules", new PlacementRulesForm { HigherPackageLpa = lpa, IncreasePercent = more }).Ok();

        await Expect();
        await Rules(12, null); await Expect(better);
        await Rules(null, 5); await Expect(better, similar);
        await Rules(null, 50); await Expect();
        await Rules(11, 5); await Expect(better, similar);
        await Rules(12, null);
        await student.PostAsync($"/api/v1/drives/{similar}/register", null).Fails(403);
        await student.PostAsync($"/api/v1/drives/{better}/register", null).Ok();
        await admin.PutAsJsonAsync("/api/v1/admin/rules", new PlacementRulesForm { HigherPackageLpa = -1 }).Fails(400);
        Assert.True(id > 0);
    }

    [Fact]
    public async Task Only_the_admin_changes_rules_and_reads_the_log()
    {
        var admin = await app.Admin();
        var officer = await app.Activate(await admin.PostAsJsonAsync("/api/v1/admin/staff", new OfficerForm { FullName = "Rules Officer", Email = "rules@test.edu" }).Read<AccountLinkDto>());
        await officer.GetAsync("/api/v1/admin/rules").Ok();
        await officer.PutAsJsonAsync("/api/v1/admin/rules", new PlacementRulesForm { HigherPackageLpa = 1 }).Fails(403);
        await officer.GetAsync("/api/v1/admin/activity").Fails(403);

        var (student, id, form) = await app.Student(officer);
        form.Cgpa = 9.5; form.Phone = "9000000001";
        await officer.PutAsJsonAsync($"/api/v1/admin/students/{id}", form).Ok();
        await officer.PostAsync($"/api/v1/admin/accounts/{id}/link", null).Ok();
        var lines = (await admin.Fetch<PagedResult<ActivityDto>>($"/api/v1/admin/activity?search={form.RollNumber}")).Items;
        Assert.All(lines, l => Assert.Equal(l.Detail.StartsWith("Chose") ? form.FullName : "Rules Officer", l.Actor));
        Assert.Contains(lines, l => l is { Area: ActivityArea.Marks, Detail: "CGPA: 8 → 9.5" });
        Assert.Contains(lines, l => l.Detail == "Contact details changed");
        Assert.Contains(lines, l => l.Detail == "Password reset link created");
        Assert.DoesNotContain(lines, l => l.Detail.Contains("9000000001"));

        // Results, drives and offers are recorded too.
        var drive = await TestApp.OpenDrive(officer, f => f.CompanyName = "Loggable");
        await student.PostAsync($"/api/v1/drives/{drive}/register", null).Ok();
        var stage = (await officer.Fetch<DriveDetailDto>($"/api/v1/drives/{drive}")).Stages[0].Id;
        var reg = (await officer.Fetch<List<CandidateDto>>($"/api/v1/drives/{drive}/candidates")).Single().RegistrationId;
        await officer.PostAsJsonAsync($"/api/v1/drives/{drive}/stage", new { registrationIds = new[] { reg }, stageId = stage, outcome = "Selected", note = "Top score" }).Ok();
        await officer.PostAsJsonAsync($"/api/v1/offers/drive/{drive}", new IssueOffersRequest { RegistrationIds = [reg], Offer = new() { PackageLpa = 7, RespondBy = DateTime.UtcNow.AddDays(2) } }).Ok();
        var version = (await student.Fetch<List<MyOfferDto>>("/api/v1/offers/mine")).Single().Offer.Version;
        await student.PostAsJsonAsync($"/api/v1/offers/{reg}/reply", new OfferReply { Accept = true, Version = version }).Ok();
        var log = (await admin.Fetch<PagedResult<ActivityDto>>("/api/v1/admin/activity?search=loggable")).Items.Select(l => $"{l.Actor}|{l.Area}|{l.Detail}").ToList();
        Assert.Contains("Rules Officer|Drives|Draft created", log);
        Assert.Contains("Rules Officer|Drives|Changed to open", log);
        Assert.Contains("Rules Officer|Results|Loggable – Engineer: Selected at Online test (Top score)", log);
        Assert.Contains("Rules Officer|Offers|Loggable: offer made, 7 LPA", log);
        Assert.Contains($"{form.FullName}|Offers|Loggable: offer accepted", log);
    }

    [Fact]
    public async Task Earlier_years_join_the_comparison()
    {
        var admin = await app.Admin();
        await app.Student(admin);
        Task<HttpResponseMessage> Add(int year, int students, int placed, double? avg = null, double? high = null) =>
            admin.PostAsJsonAsync("/api/v1/admin/reports/past-years", new PastYearForm { Year = year, Students = students, Placed = placed, AveragePackage = avg, HighestPackage = high });
        await Add(2025, 100, 101).Fails(400);
        await Add(2025, 100, 60, 9, 8).Fails(400);
        await Add(2027, 100, 60).Fails(409);
        await Add(2025, 200, 150, 5.5, 20).Ok();
        await Add(2025, 200, 160, 5.5, 20).Ok();
        var trend = (await admin.Fetch<PlacementReportDto>("/api/v1/admin/reports/placement")).Trend;
        Assert.Equal([(2025, true), (2027, false)], trend.Select(t => (t.Year, t.ByHand)));
        Assert.Equal(80, trend[0].Rate);
        Assert.DoesNotContain((await admin.Fetch<PlacementReportDto>("/api/v1/admin/reports/placement?department=CSE")).Trend, t => t.ByHand);
        await admin.GetAsync("/api/v1/admin/reports/placement/export").Ok();
        await admin.DeleteAsync("/api/v1/admin/reports/past-years/2025").Ok();
        await admin.DeleteAsync("/api/v1/admin/reports/past-years/2025").Fails(404);
    }
}

public class TwoStepTests(TestApp app) : IClassFixture<TestApp>
{
    private Task<HttpResponseMessage> Login(string email, string? code = null) => app.CreateClient().PostAsJsonAsync("/api/v1/auth/login", new LoginRequest { Email = email, Password = TestApp.Password, Code = code });
    private static string Now(string secret, int ahead = 0) => Totp.Code(secret, Totp.StepAt(DateTime.UtcNow) + ahead);

    [Theory] // Published examples from RFC 6238, shortened to six digits.
    [InlineData(59, "287082"), InlineData(1111111109, "081804"), InlineData(1234567890, "005924"), InlineData(20000000000, "353130")]
    public void Codes_match_the_standard(long seconds, string code) => Assert.Equal(code, Totp.Code("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", seconds / 30));

    [Fact]
    public async Task Staff_can_protect_their_account_with_a_second_step()
    {
        const string email = "secure@test.edu";
        var admin = await app.Admin();
        var link = await admin.PostAsJsonAsync("/api/v1/admin/staff", new OfficerForm { FullName = "Secure", Email = email }).Read<AccountLinkDto>();
        var officer = await app.Activate(link);
        await officer.PostAsJsonAsync("/api/v1/me/two-step/start", new PasswordRequest { Password = "wrong" }).Fails(400);
        var setup = await officer.PostAsJsonAsync("/api/v1/me/two-step/start", new PasswordRequest { Password = TestApp.Password }).Read<TwoStepSetupDto>();
        Assert.StartsWith("data:image/png;base64,", setup.QrImage);
        Assert.False((await Login(email).Read<AuthResponse>()).NeedsCode); // Not on until confirmed.
        await officer.PostAsJsonAsync("/api/v1/me/two-step/confirm", new TwoStepCodeRequest { Password = TestApp.Password, Code = "12345" }).Fails(400);
        var used = Now(setup.Secret);
        var on = await officer.PostAsJsonAsync("/api/v1/me/two-step/confirm", new TwoStepCodeRequest { Password = TestApp.Password, Code = used }).Read<TwoStepOnDto>();
        Assert.Equal(10, on.RecoveryCodes.Distinct().Count());

        var half = await Login(email).Read<AuthResponse>();
        Assert.Equal((true, "", ""), (half.NeedsCode, half.AccessToken, half.RefreshToken));
        await Login(email, used).Fails(401); // Each code works once.
        Assert.NotEqual("", (await Login(email, Now(setup.Secret, 1)).Read<AuthResponse>()).AccessToken);
        Assert.NotEqual("", (await Login(email, on.RecoveryCodes[0].ToLowerInvariant()).Read<AuthResponse>()).AccessToken);
        await Login(email, on.RecoveryCodes[0]).Fails(401);

        // A reset link changes the password but does not skip the second step.
        var id = await app.WithDb(db => db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync());
        var reset = await admin.PostAsync($"/api/v1/admin/accounts/{id}/link", null).Read<AccountLinkDto>();
        var viaLink = await app.CreateClient().PostAsJsonAsync("/api/v1/auth/set-password", new SetPasswordRequest { Token = reset.Link.Split("token=")[1], Password = TestApp.Password, ConfirmPassword = TestApp.Password }).Read<AuthResponse>();
        Assert.Equal((true, ""), (viaLink.NeedsCode, viaLink.AccessToken));

        officer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", on.Auth.AccessToken);
        Assert.Equal(new TwoStepStatusDto(true, 9), await officer.Fetch<TwoStepStatusDto>("/api/v1/me/two-step"));
        await officer.PostAsync($"/api/v1/admin/accounts/{id}/two-step-off", null).Fails(403);
        await admin.PostAsync($"/api/v1/admin/accounts/{id}/two-step-off", null).Ok();
        Assert.False((await Login(email).Read<AuthResponse>()).NeedsCode);
    }

    [Fact]
    public async Task Guessing_codes_locks_the_account()
    {
        const string email = "guess@test.edu";
        var admin = await app.Admin();
        var officer = await app.Activate(await admin.PostAsJsonAsync("/api/v1/admin/staff", new OfficerForm { FullName = "Guess", Email = email }).Read<AccountLinkDto>());
        var setup = await officer.PostAsJsonAsync("/api/v1/me/two-step/start", new PasswordRequest { Password = TestApp.Password }).Read<TwoStepSetupDto>();
        await officer.PostAsJsonAsync("/api/v1/me/two-step/confirm", new TwoStepCodeRequest { Password = TestApp.Password, Code = Now(setup.Secret) }).Ok();
        for (var i = 0; i < 5; i++)
        {
            Assert.True((await Login(email).Read<AuthResponse>()).NeedsCode); // The right password alone does not clear the count.
            await Login(email, "WRONGCODE1").Fails(401);
        }
        await Login(email, Now(setup.Secret, 1)).Fails(429);
        var (student, _, _) = await app.Student(admin);
        await student.GetAsync("/api/v1/me/two-step").Fails(403);
    }
}

public class SkillTests(TestApp app) : IClassFixture<TestApp>
{
    [Theory]
    [InlineData("You will write C# services with ASP.NET Core and React.js.", "C#,.NET,React")]
    [InlineData("Strong Java, not JavaScript. Knows C++.", "Java,JavaScript,C++")]
    [InlineData("We excel at going places. Spring intake, swift reply, rest assured.", "")]
    [InlineData("Build React Native apps; REST APIs; CI/CD", "REST APIs,CI/CD,React Native")]
    [InlineData("MS Excel and Power BI", "Power BI,Excel")]
    public void Skills_are_found_in_plain_text(string text, string expected) => Assert.Equal(expected.Split(',', StringSplitOptions.RemoveEmptyEntries).Order(), SkillCatalog.Find(text).Order());

    [Fact]
    public async Task Drive_shows_which_skills_the_profile_and_resume_cover()
    {
        var staff = await app.Admin();
        var (student, _, _) = await app.Student(staff);
        var drive = await TestApp.OpenDrive(staff, f => f.Description = "Needs C#, SQL, Docker and Azure.");
        Task<SkillMatchDto> Match() => student.Fetch<SkillMatchDto>($"/api/v1/drives/{drive}/skills");
        Assert.Equal((0, 4, false), ((await Match()).Have.Count, (await Match()).Missing.Count, (await Match()).HasResume));
        await student.PutAsJsonAsync("/api/v1/me/profile", new ProfileForm { Skills = "c, sql" }).Ok();
        Assert.Equal(["SQL"], (await Match()).Have);

        var pdf = new PdfDocumentBuilder();
        var font = pdf.AddStandard14Font(Standard14Font.Helvetica);
        var page = pdf.AddPage(PageSize.A4);
        for (var i = 0; i < 6; i++) page.AddText("Built C# services in Docker for a college project team", 12, new PdfPoint(40, 700 - i * 20), font);
        var bytes = pdf.Build();
        await student.PostAsync("/api/v1/me/resume", new MultipartFormDataContent { { new ByteArrayContent(bytes), "file", "cv.pdf" } }).Ok();
        var m = await Match();
        Assert.Equal(("C#,SQL,Docker", "Azure", true), (string.Join(',', m.Have), string.Join(',', m.Missing), m.ResumeReadable));

        // A damaged PDF is accepted, and resumes from before this feature are read on first use.
        await student.PostAsync("/api/v1/me/resume", new MultipartFormDataContent { { new ByteArrayContent("%PDF-1.4 junk"u8.ToArray()), "file", "cv.pdf" } }).Ok();
        Assert.False((await Match()).ResumeReadable);
        await app.WithDb(db => db.Resumes.ExecuteUpdateAsync(s => s.SetProperty(r => r.Content, bytes).SetProperty(r => r.FoundSkills, (string?)null)));
        Assert.Equal(3, (await Match()).Have.Count);
        var draft = await staff.PostAsJsonAsync("/api/v1/drives", TestApp.DriveForm()).Read<int>();
        await student.GetAsync($"/api/v1/drives/{draft}/skills").Fails(404);
    }
}
