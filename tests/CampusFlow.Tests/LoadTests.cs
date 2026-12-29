using System.Net.Http.Json;
using CampusFlow.Shared;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Tests;

public class LoadTests(TestApp app) : IClassFixture<TestApp>
{
    [Fact]
    public async Task A_class_signing_in_together_all_get_in()
    {
        var staff = await app.Admin();
        var (_, email) = await NewStudent(staff);
        var replies = await Task.WhenAll(Enumerable.Range(0, 60).Select(_ => app.CreateClient().PostAsJsonAsync("/api/v1/auth/login", new LoginRequest { Email = email, Password = TestApp.Password })));
        Assert.All(replies, r => Assert.True(r.IsSuccessStatusCode, r.StatusCode.ToString()));
    }

    /// <summary>The overview counts in bulk, so it is held to the drive page's own figures.</summary>
    [Fact]
    public async Task Overview_progress_matches_each_drive()
    {
        var staff = await app.Admin();
        var people = new List<HttpClient>();
        foreach (var dept in new[] { "CSE", "CSE", "CSE", "ECE", "MECH" }) people.Add((await app.Student(staff, app.NewStudent(dept))).Client);
        var first = await TestApp.OpenDrive(staff, f => (f.Departments, f.AllowPlacedStudents) = (["CSE", "ECE"], false));
        var second = await TestApp.OpenDrive(staff, f => (f.Departments, f.AllowPlacedStudents) = ([], false));
        await people[0].PostAsync($"/api/v1/drives/{first}/register", null).Ok();
        await people[0].PostAsync($"/api/v1/drives/{second}/register", null).Ok();
        await people[1].PostAsJsonAsync($"/api/v1/drives/{second}/decline", new DeclineRequest { Reason = "Higher studies" }).Ok();
        await people[2].PostAsync($"/api/v1/drives/{second}/register", null).Ok();
        await people[2].PostAsync($"/api/v1/drives/{second}/withdraw", null).Ok();
        var d = await people[0].Fetch<DriveDetailDto>($"/api/v1/drives/{first}");
        // Placed by the first drive: still eligible there, no longer on the second.
        await staff.PostAsJsonAsync($"/api/v1/drives/{first}/stage", new StageUpdateRequest { StageId = d.Stages[0].Id, Outcome = StageOutcome.Selected, RegistrationIds = [d.MyRegistration!.Id] }, TestApp.Json).Ok();

        var o = await staff.Fetch<AnalyticsDto>("/api/v1/admin/analytics");
        foreach (var id in new[] { first, second })
        {
            var a = await staff.Fetch<AssuranceDto>($"/api/v1/drives/{id}/assurance");
            var p = o.Drives.Single(x => x.DriveId == id);
            Assert.Equal((a.Eligible, a.Registered + a.Declined), (p.Eligible, p.Responded));
        }
        var firstRow = o.Drives.Single(x => x.DriveId == first);
        Assert.Equal((1, 1, 1), (firstRow.Responded, firstRow.Registered, firstRow.Selected));
        var secondRow = o.Drives.Single(x => x.DriveId == second);
        Assert.True(firstRow.Eligible > 0 && secondRow.Eligible > 0);
        Assert.Equal((1, 1), (secondRow.Responded, secondRow.Registered));
    }

    [Fact]
    public async Task Imported_students_each_get_a_working_activation_link()
    {
        // Workers are off in tests, so nothing is really sent.
        await using var mailing = app.WithWebHostBuilder(b => { b.UseSetting("EMAIL_FROM", "office@test.edu"); b.UseSetting("BREVO_API_KEY", "test"); });
        var staff = mailing.CreateClient();
        staff.DefaultRequestHeaders.Authorization = (await app.Admin()).DefaultRequestHeaders.Authorization;
        var csv = "Name,Email,Roll number,Department,Graduation year,CGPA,10th percentage,12th percentage\n" + string.Join('\n', Enumerable.Range(1, 40).Select(i => $"Bulk {i},bulk{i}@test.edu,BK{i:00},CSE,2035,8,80,80"));
        Assert.Equal(40, (await staff.Upload("/api/v1/admin/students/import?commit=true", csv).Read<ImportResultDto>()).Created);

        var mail = await app.WithDb(db => db.Outbox.Where(o => o.ToEmail!.StartsWith("bulk")).ToListAsync());
        Assert.Equal(40, mail.Select(m => m.Link).Distinct().Count());
        var last = mail.Single(m => m.ToEmail == "bulk40@test.edu");
        var signedIn = await app.CreateClient().PostAsJsonAsync("/api/v1/auth/set-password", new SetPasswordRequest { Token = last.Link!.Split("token=")[1], Password = TestApp.Password, ConfirmPassword = TestApp.Password }).Read<AuthResponse>();
        Assert.Equal("Bulk 40", signedIn.User.FullName);
        // Importing the same file again changes nothing and emails no one.
        Assert.Equal(40, (await staff.Upload("/api/v1/admin/students/import?commit=true", csv).Read<ImportResultDto>()).Unchanged);
        Assert.Equal(40, await app.WithDb(db => db.Outbox.CountAsync(o => o.ToEmail!.StartsWith("bulk"))));
    }

    private async Task<(HttpClient, string)> NewStudent(HttpClient staff)
    {
        var form = app.NewStudent();
        return ((await app.Student(staff, form)).Client, form.Email);
    }
}
