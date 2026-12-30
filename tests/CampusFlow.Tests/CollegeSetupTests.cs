using System.Net.Http.Json;
using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace CampusFlow.Tests;

public class CollegeSetupTests(TestApp app) : IClassFixture<TestApp>
{
    private const string Import = "/api/v1/admin/students/import?commit=true";

    private Task<HttpResponseMessage> Login(string email, string password) =>
        app.CreateClient().PostAsJsonAsync("/api/v1/auth/login", new LoginRequest { Email = email, Password = password });
    private Task<HttpResponseMessage> Choose(string token, string password) =>
        app.CreateClient().PostAsJsonAsync("/api/v1/auth/set-password", new SetPasswordRequest { Token = token, Password = password, ConfirmPassword = password });

    [Fact]
    public async Task First_password_only_lets_a_student_choose_their_own()
    {
        var staff = await app.Admin();
        await staff.Upload(Import, "Name,Email,Roll number,Department,Graduation year\nRavi,10000000001@klu.test,10000000001,AI,2027").Ok();
        await Login("10000000001@klu.test", "10000000002").Fails(401);
        var first = await Login("10000000001@klu.test", "10000000001").Read<AuthResponse>();
        Assert.Equal(("", ""), (first.AccessToken, first.RefreshToken));
        Assert.NotNull(first.ChoosePasswordToken);
        await Choose(first.ChoosePasswordToken, "10000000001").Fails(400);
        Assert.NotEqual("", (await Choose(first.ChoosePasswordToken, "My-own-1").Read<AuthResponse>()).AccessToken);
        await Login("10000000001@klu.test", "10000000001").Fails(401);
        Assert.Null((await Login("10000000001@klu.test", "My-own-1").Read<AuthResponse>()).ChoosePasswordToken);

        // Officers have to use their link: their email name is not a password.
        await staff.PostAsJsonAsync("/api/v1/admin/staff", new OfficerForm { FullName = "Officer", Email = "placement01@klu.test" }).Ok();
        await Login("placement01@klu.test", "placement01").Fails(401);
    }

    [Fact]
    public async Task Students_can_join_without_marks_and_get_them_later()
    {
        var staff = await app.Admin();
        await staff.Upload(Import, "Name,Email,Roll number,Department,Graduation year,Phone,Personal email\nMeena,m1@klu.test,M1,ECE,2027,9000000001,meena@home.test").Ok();
        var student = await app.Activate(await staff.PostAsync($"/api/v1/admin/accounts/{await app.WithDb(db => db.Users.Where(u => u.Email == "m1@klu.test").Select(u => u.Id).SingleAsync())}/link", null).Read<AccountLinkDto>());
        var drive = await TestApp.OpenDrive(staff, f => f.Departments = ["ECE"]);
        var detail = await student.Fetch<DriveDetailDto>($"/api/v1/drives/{drive}");
        Assert.Equal("Not added yet", detail.Eligibility!.Checks.Single(c => c.Label == "CGPA").Actual);
        Assert.False(detail.Eligibility.Eligible);

        var r = await staff.Upload(Import, "Roll number,CGPA,10th percentage\nM1,8.2,91").Read<ImportResultDto>();
        Assert.Equal((1, 0), (r.Updated, r.Failed));
        var a = (await staff.Fetch<PagedResult<StudentAccountDto>>("/api/v1/admin/students?search=m1@klu")).Items.Single().Academic;
        Assert.Equal(("Meena", "ECE", 2027, 8.2, 91.0, 0.0, "9000000001", "meena@home.test"), (a.FullName, a.Department, a.GraduationYear, a.Cgpa, a.TenthPercent, a.TwelfthPercent, a.Phone, a.PersonalEmail));
        Assert.True((await student.Fetch<DriveDetailDto>($"/api/v1/drives/{drive}")).Eligibility!.Eligible);
    }

    [Fact]
    public async Task There_is_only_ever_one_admin()
    {
        var admin = await app.Admin();
        await admin.PostAsJsonAsync("/api/v1/admin/staff", new { fullName = "Second", email = "second@klu.test", role = "Admin" }, TestApp.Json).Ok();
        Assert.Equal(UserRole.Officer, await app.WithDb(db => db.Users.Where(u => u.Email == "second@klu.test").Select(u => u.Role).SingleAsync()));

        // New values in the hosting settings change nothing once there is an admin.
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ADMIN_EMAIL"] = "other@klu.test", ["ADMIN_PASSWORD"] = "Other@123", ["SEED_DEMO_DATA"] = "false" }).Build();
        await app.WithDb(async db => { await Seeder.RunAsync(db, settings, false, NullLogger.Instance); return 0; });
        Assert.Equal(["admin@test.edu"], await app.WithDb(db => db.Users.Where(u => u.Role == UserRole.Admin).Select(u => u.Email).ToListAsync()));

        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TEST_DATABASE_URL"))) return;
        await Assert.ThrowsAsync<DbUpdateException>(() => app.ChangeDb(db => { db.Users.Add(new User { FullName = "X", Email = "x@klu.test", Role = UserRole.Admin }); return Task.CompletedTask; }));
    }
}

public class SampleDataTests(TestApp app) : IClassFixture<TestApp>
{
    [Fact]
    public async Task Samples_go_for_good_and_real_students_stay()
    {
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["SEED_DEMO_DATA"] = "true", ["DEMO_PASSWORD"] = TestApp.Password }).Build();
        Task Start() => app.WithDb(async db => { await Seeder.RunAsync(db, settings, false, NullLogger.Instance); return 0; });
        var admin = await app.Admin();
        await Start();
        var (student, id, _) = await app.Student(admin);
        var officer = await app.SignIn("officer@campusflow.example");
        await officer.GetAsync("/api/v1/admin/sample-data").Fails(403);
        await officer.DeleteAsync("/api/v1/admin/sample-data").Fails(403);

        var before = await admin.Fetch<SampleDataDto>("/api/v1/admin/sample-data");
        Assert.Equal((18, true), (before.Students, before.Officer));
        Assert.NotEmpty(before.Drives);
        await admin.DeleteAsync("/api/v1/admin/sample-data?withOfficer=false").Ok();
        Assert.Equal((0, true, before.Drives.Count), await Left());
        await admin.DeleteAsync("/api/v1/admin/sample-data?withOfficer=true").Ok();
        Assert.Equal((0, false, 0), await Left());

        Assert.Equal([id], await app.WithDb(db => db.Students.Select(s => s.UserId).ToListAsync()));
        await student.GetAsync("/api/v1/me/dashboard").Ok();
        await admin.GetAsync("/api/v1/admin/analytics").Ok();
        await app.ChangeDb(async db => await db.Users.Where(u => u.Id == id).ExecuteDeleteAsync());
        await Start(); // Empty again, yet the samples stay away.
        Assert.Equal((0, false, 0), await Left());

        async Task<(int, bool, int)> Left() { var s = await admin.Fetch<SampleDataDto>("/api/v1/admin/sample-data"); return (s.Students, s.Officer, s.Drives.Count); }
    }
}
