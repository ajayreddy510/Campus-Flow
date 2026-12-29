using System.Net.Http.Json;
using CampusFlow.Api.Core;
using CampusFlow.Api.Services;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CampusFlow.Tests;

public class DriveTests(TestApp app) : IClassFixture<TestApp>
{
    [Fact]
    public async Task Student_registers_once_and_can_withdraw()
    {
        var staff = await app.Admin();
        var (student, _, _) = await app.Student(staff);
        var id = await TestApp.OpenDrive(staff);
        await student.PostAsync($"/api/v1/drives/{id}/register", null).Ok();
        await student.PostAsync($"/api/v1/drives/{id}/register", null).Fails(409);
        Assert.Equal(RegistrationStatus.Registered, (await student.Fetch<DriveDetailDto>($"/api/v1/drives/{id}")).MyRegistration!.Status);
        await student.PostAsync($"/api/v1/drives/{id}/withdraw", null).Ok();
        await student.PostAsync($"/api/v1/drives/{id}/register", null).Ok();
    }

    [Theory]
    [InlineData("ECE", 9, 0, "department")]
    [InlineData("CSE", 6.9, 0, "cgpa")]
    [InlineData("CSE", 9, 1, "active backlogs")]
    public async Task Ineligible_student_is_refused_with_the_reason(string dept, double cgpa, int backlogs, string reason)
    {
        var staff = await app.Admin();
        var (student, _, _) = await app.Student(staff, app.NewStudent(dept, cgpa, backlogs));
        var id = await TestApp.OpenDrive(staff);
        Assert.Contains(reason, await student.PostAsync($"/api/v1/drives/{id}/register", null).Fails(403));
    }

    [Fact]
    public async Task Closed_and_draft_drives_do_not_accept_registrations()
    {
        var staff = await app.Admin();
        var (student, _, _) = await app.Student(staff);
        var draft = await staff.PostAsJsonAsync("/api/v1/drives", TestApp.DriveForm()).Read<int>();
        await student.GetAsync($"/api/v1/drives/{draft}").Fails(404);
        await student.PostAsync($"/api/v1/drives/{draft}/register", null).Fails(404);
        var open = await TestApp.OpenDrive(staff);
        await app.ChangeDb(async db => (await db.Drives.SingleAsync(d => d.Id == open)).RegistrationDeadline = DateTime.UtcNow.AddMinutes(-1));
        await student.PostAsync($"/api/v1/drives/{open}/register", null).Fails(409);
    }

    [Fact]
    public async Task Placed_student_is_blocked_unless_the_drive_allows_it()
    {
        var staff = await app.Admin();
        var placedBefore = (await staff.Fetch<AnalyticsDto>("/api/v1/admin/analytics")).Placed;
        var (student, _, _) = await app.Student(staff);
        var first = await TestApp.OpenDrive(staff);
        await student.PostAsync($"/api/v1/drives/{first}/register", null).Ok();
        var candidate = (await staff.Fetch<List<CandidateDto>>($"/api/v1/drives/{first}/candidates")).Single();
        var stage = (await staff.Fetch<DriveDetailDto>($"/api/v1/drives/{first}")).Stages[1];
        await staff.PostAsJsonAsync($"/api/v1/drives/{first}/stage", new StageUpdateRequest { RegistrationIds = [candidate.RegistrationId], StageId = stage.Id, Outcome = StageOutcome.Selected }, TestApp.Json).Ok();

        await student.PostAsync($"/api/v1/drives/{await TestApp.OpenDrive(staff)}/register", null).Fails(403);
        await student.PostAsync($"/api/v1/drives/{await TestApp.OpenDrive(staff, f => f.AllowPlacedStudents = true)}/register", null).Ok();
        var notes = await student.Fetch<NotificationListDto>("/api/v1/me/notifications");
        Assert.Contains(notes.Items, n => n.Title.StartsWith("You are selected"));
        Assert.Equal(placedBefore + 1, (await staff.Fetch<AnalyticsDto>("/api/v1/admin/analytics")).Placed);
    }

    [Fact]
    public async Task Assurance_tracks_every_eligible_student()
    {
        var staff = await app.Admin();
        const string dept = "BIOTECH";
        var (a, _, _) = await app.Student(staff, app.NewStudent(dept));
        var (b, _, _) = await app.Student(staff, app.NewStudent(dept));
        var (c, cId, _) = await app.Student(staff, app.NewStudent(dept));
        await app.Student(staff, app.NewStudent(dept));
        await app.Student(staff, app.NewStudent(dept, cgpa: 5));
        var id = await TestApp.OpenDrive(staff, f => f.Departments = [dept]);
        await a.PostAsync($"/api/v1/drives/{id}/register", null).Ok();
        await b.PostAsJsonAsync($"/api/v1/drives/{id}/decline", new DeclineRequest { Reason = "Higher studies" }).Ok();
        await c.GetAsync($"/api/v1/drives/{id}").Ok();

        var r = await staff.Fetch<AssuranceDto>($"/api/v1/drives/{id}/assurance");
        Assert.Equal((4, 3, 1, 1, 2), (r.Eligible, r.Seen, r.Registered, r.Declined, r.NoResponse));
        Assert.Equal("Higher studies", r.DeclinedStudents.Single().DeclineReason);
        Assert.True(r.Waiting.Single(w => w.StudentId == cId).Seen);

        Assert.Equal(2, (await staff.PostAsync($"/api/v1/drives/{id}/remind", null).Read<CountDto>()).Count);
        await staff.PostAsync($"/api/v1/drives/{id}/remind", null).Fails(409);
        Assert.Contains((await c.Fetch<NotificationListDto>("/api/v1/me/notifications")).Items, n => n.Title.StartsWith("Reminder"));
        Assert.DoesNotContain((await a.Fetch<NotificationListDto>("/api/v1/me/notifications")).Items, n => n.Title.StartsWith("Reminder"));
    }

    [Fact]
    public async Task Import_previews_then_commits_and_reports_bad_rows()
    {
        var staff = await app.Admin();
        var (one, _, f1) = await app.Student(staff);
        var (two, _, f2) = await app.Student(staff);
        var (_, _, f3) = await app.Student(staff);
        var id = await TestApp.OpenDrive(staff);
        await one.PostAsync($"/api/v1/drives/{id}/register", null).Ok();
        await two.PostAsync($"/api/v1/drives/{id}/register", null).Ok();
        var csv = $"Roll No,Round,Result,Remarks\n{f1.RollNumber},online TEST,Passed,\"Good, clear work\"\n{f2.RollNumber},Online test,fail,\n{f3.RollNumber},Online test,Passed,\nNOPE,Online test,Passed,\n{f1.RollNumber},Final,Passed,\n{f2.RollNumber},Interview,maybe,";

        var preview = await staff.Upload($"/api/v1/drives/{id}/import?commit=false", csv).Read<ImportResultDto>();
        Assert.Equal((6, 2, 4), (preview.Total, preview.Valid, preview.Failed));
        Assert.All(await staff.Fetch<List<CandidateDto>>($"/api/v1/drives/{id}/candidates"), c => Assert.Equal(RegistrationStatus.Registered, c.Status));

        await staff.Upload($"/api/v1/drives/{id}/import?commit=true", csv).Ok();
        var after = await staff.Fetch<List<CandidateDto>>($"/api/v1/drives/{id}/candidates");
        Assert.Equal(RegistrationStatus.InProgress, after.Single(c => c.RollNumber == f1.RollNumber).Status);
        Assert.Equal(RegistrationStatus.Rejected, after.Single(c => c.RollNumber == f2.RollNumber).Status);
        Assert.Equal("Good, clear work", (await one.Fetch<DriveDetailDto>($"/api/v1/drives/{id}")).MyRegistration!.History.Single().Note);

        var again = await staff.Upload($"/api/v1/drives/{id}/import?commit=true&addMissing=true", csv).Read<ImportResultDto>();
        Assert.Equal((1, 0, 2), (again.Created, again.Updated, again.Unchanged));
    }

    [Fact]
    public async Task Exported_workbook_and_template_can_be_read_back()
    {
        var staff = await app.Admin();
        var (student, _, form) = await app.Student(staff);
        var id = await TestApp.OpenDrive(staff);
        await student.PostAsync($"/api/v1/drives/{id}/register", null).Ok();
        Assert.True((await staff.GetByteArrayAsync($"/api/v1/drives/{id}/candidates/export")).Length > 1000);
        var file = TabularFile.ToXlsx("Results", ["Roll number", "Stage", "Outcome"], [[form.RollNumber, "Interview", "Selected"]]);
        var content = new MultipartFormDataContent { { new ByteArrayContent(file), "file", "results.xlsx" } };
        Assert.Equal(1, (await staff.PostAsync($"/api/v1/drives/{id}/import?commit=true", content).Read<ImportResultDto>()).Updated);
    }

    [Fact]
    public async Task Stage_in_use_cannot_be_removed_but_others_can_change()
    {
        var staff = await app.Admin();
        var (student, _, _) = await app.Student(staff);
        var id = await TestApp.OpenDrive(staff);
        await student.PostAsync($"/api/v1/drives/{id}/register", null).Ok();
        var d = await staff.Fetch<DriveDetailDto>($"/api/v1/drives/{id}");
        var c = (await staff.Fetch<List<CandidateDto>>($"/api/v1/drives/{id}/candidates")).Single();
        await staff.PostAsJsonAsync($"/api/v1/drives/{id}/stage", new StageUpdateRequest { RegistrationIds = [c.RegistrationId], StageId = d.Stages[0].Id, Outcome = StageOutcome.Shortlisted }, TestApp.Json).Ok();
        var form = d.Drive;
        form.Stages.RemoveAt(0);
        await staff.PutAsJsonAsync($"/api/v1/drives/{id}", form, TestApp.Json).Fails(409);
        form.Stages = [new() { Id = d.Stages[0].Id, Name = "Screening" }, new() { Name = "Group discussion" }];
        await staff.PutAsJsonAsync($"/api/v1/drives/{id}", form, TestApp.Json).Ok();
        Assert.Equal(["Screening", "Group discussion"], (await staff.Fetch<DriveDetailDto>($"/api/v1/drives/{id}")).Stages.Select(s => s.Name));
    }

    [Fact]
    public async Task Housekeeping_closes_drives_and_reminds_once()
    {
        var staff = await app.Admin();
        const string dept = "CIVIL";
        var (student, _, _) = await app.Student(staff, app.NewStudent(dept));
        var due = await TestApp.OpenDrive(staff, f => { f.Departments = [dept]; f.CompanyName = "Soon"; f.RegistrationDeadline = DateTime.UtcNow.AddHours(20); });
        var past = await TestApp.OpenDrive(staff);
        await app.ChangeDb(async db =>
        {
            (await db.Drives.SingleAsync(d => d.Id == due)).PublishedAt = DateTime.UtcNow.AddDays(-2);
            (await db.Drives.SingleAsync(d => d.Id == past)).RegistrationDeadline = DateTime.UtcNow.AddMinutes(-1);
        });
        for (var i = 0; i < 2; i++)
        {
            await using var scope = app.Services.CreateAsyncScope();
            await HousekeepingWorker.RunAsync(scope.ServiceProvider, app.Services.GetRequiredService<AppOptions>());
        }
        Assert.Equal(DriveStatus.Closed, (await staff.Fetch<DriveDetailDto>($"/api/v1/drives/{past}")).Status);
        Assert.Single((await student.Fetch<NotificationListDto>("/api/v1/me/notifications")).Items, n => n.Title.StartsWith("Closing soon: Soon"));
    }
}
