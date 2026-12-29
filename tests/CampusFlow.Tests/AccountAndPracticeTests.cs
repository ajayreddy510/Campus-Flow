using System.Net.Http.Json;
using CampusFlow.Api.Core;
using CampusFlow.Api.Data;
using CampusFlow.Api.Services;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Tests;

public class AccountAndPracticeTests(TestApp app) : IClassFixture<TestApp>
{
    [Fact]
    public async Task Student_import_creates_updates_and_explains_errors()
    {
        var staff = await app.Admin();
        const string head = "Name,Email,Roll number,Department,Program,Graduation year,CGPA,10th percentage,12th percentage,Active backlogs\n";
        var csv = head + "Asha,asha@test.edu,X1,cse,B.Tech,2027,8.5,90,91%,0\nBen,ben@test.edu,X2,IT,B.Tech,2027,85,90,91,0\nCara,bad-email,X3,IT,B.Tech,2027,8,90,91,0\nDup,asha@test.edu,X4,IT,B.Tech,2027,8,90,91,0";
        var r = await staff.Upload("/api/v1/admin/students/import?commit=true", csv).Read<ImportResultDto>();
        Assert.Equal((1, 3), (r.Created, r.Failed));
        Assert.Contains("CGPA", r.Rows[1].Error);
        var saved = (await staff.Fetch<PagedResult<StudentAccountDto>>("/api/v1/admin/students?search=asha")).Items.Single();
        Assert.Equal(("CSE", 91.0), (saved.Academic.Department, saved.Academic.TwelfthPercent));

        r = await staff.Upload("/api/v1/admin/students/import?commit=true", head + "Asha,asha@test.edu,X1,CSE,B.Tech,2027,8.9,90,91,0").Read<ImportResultDto>();
        Assert.Equal((0, 1), (r.Created, r.Updated));
    }

    [Fact]
    public async Task Broadcast_reaches_only_its_audience()
    {
        var staff = await app.Admin();
        var (mba, _, _) = await app.Student(staff, app.NewStudent("MBA"));
        var (mca, _, _) = await app.Student(staff, app.NewStudent("MCA"));
        var form = new BroadcastForm { Subject = "Hall change", Message = "Go to Hall 2", Audience = BroadcastAudience.FilteredStudents, Departments = ["MBA"] };
        Assert.Equal(1, (await staff.PostAsJsonAsync("/api/v1/admin/broadcasts/count", AudienceRequest.From(form), TestApp.Json).Read<CountDto>()).Count);
        await staff.PostAsJsonAsync("/api/v1/admin/broadcasts", form, TestApp.Json).Ok();
        var inbox = await mba.Fetch<NotificationListDto>("/api/v1/me/notifications");
        Assert.Contains(inbox.Items, n => n.Title == "Hall change" && !n.Read);
        Assert.DoesNotContain((await mca.Fetch<NotificationListDto>("/api/v1/me/notifications")).Items, n => n.Title == "Hall change");
        await mba.PostAsync("/api/v1/me/notifications/read", null).Ok();
        Assert.Equal(0, (await mba.Fetch<NotificationListDto>("/api/v1/me/notifications")).Unread);
    }

    [Fact]
    public async Task Student_can_edit_contact_details_but_not_academics()
    {
        var staff = await app.Admin();
        var (student, _, form) = await app.Student(staff);
        await student.PutAsJsonAsync("/api/v1/me/profile", new { phone = "99999", cgpa = 10, resumeUrl = "https://example.com/cv.pdf" }).Ok();
        var p = await student.Fetch<StudentProfileDto>("/api/v1/me/profile");
        Assert.Equal((form.Cgpa, "99999"), (p.Academic.Cgpa, p.Profile.Phone));
        await student.PutAsJsonAsync("/api/v1/me/profile", new ProfileForm { ResumeUrl = "javascript:alert(1)" }).Fails(400);
    }

    [Fact]
    public async Task Mock_interview_runs_to_a_score()
    {
        var staff = await app.Admin();
        var (student, _, _) = await app.Student(staff);
        var s = await student.PostAsJsonAsync("/api/v1/interviews", new StartInterviewRequest { TrackId = "dsa", QuestionCount = 2 }).Read<InterviewSessionDto>();
        Assert.All(s.Answers, a => Assert.Null(a.ModelAnswer));
        foreach (var a in s.Answers)
            await student.PostAsJsonAsync($"/api/v1/interviews/{s.Id}/answers", new SubmitInterviewAnswerRequest { AnswerId = a.Id, Answer = "It uses a node and an index.", DurationSeconds = 10 }).Ok();
        var done = await student.Fetch<InterviewSessionDto>($"/api/v1/interviews/{s.Id}");
        Assert.NotNull(done.CompletedAt);
        Assert.NotNull(done.OverallScore);
    }

    [Fact]
    public void Interview_scoring_rewards_full_answers()
    {
        foreach (var q in InterviewQuestionBank.Tracks.SelectMany(t => t.Questions).Where(q => !q.Id.StartsWith("hr")))
        {
            var model = InterviewService.Evaluate(q, q.ModelAnswer, 60);
            Assert.True(model.Score >= 7, $"{q.Id} model answer scored {model.Score}, missed {string.Join(", ", model.Missed)}");
        }
        var any = InterviewQuestionBank.Question("dsa1");
        Assert.Equal(0, InterviewService.Evaluate(any, "   ", 5).Score);
        Assert.True(InterviewService.Evaluate(any, "contiguous index insert pointer cache", 5).Score < 3);
    }

    [Theory]
    [InlineData("https://fcm.googleapis.com/fcm/send/abc", true)]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/x", true)]
    [InlineData("http://fcm.googleapis.com/x", false)]
    [InlineData("https://169.254.169.254/latest", false)]
    [InlineData("https://fcm.googleapis.com.evil.example/x", false)]
    public void Push_only_goes_to_real_push_services(string url, bool ok) => Assert.Equal(ok, PushService.IsTrustedEndpoint(url));

    [Fact]
    public void Render_style_database_url_is_understood()
    {
        var cs = new Npgsql.NpgsqlConnectionStringBuilder(DatabaseSetup.ToConnectionString("postgresql://user:p%40ss@dpg-1.render.com/mydb?sslmode=require"));
        Assert.Equal(("dpg-1.render.com", 5432, "mydb", "user", "p@ss"), (cs.Host, cs.Port, cs.Database, cs.Username, cs.Password));
    }

    [Fact]
    public async Task Api_description_is_served() => await app.CreateClient().GetAsync("/openapi/v1.json").Ok();
}
