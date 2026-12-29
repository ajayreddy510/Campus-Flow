using System.Net.Http.Json;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Tests;

public class AssessmentTests(TestApp app) : IClassFixture<TestApp>
{
    private static AssessmentForm Form(Action<AssessmentForm>? edit = null)
    {
        var f = new AssessmentForm
        {
            Title = "Test", NegativeMarkPercent = 50, PassPercent = 50,
            Questions =
            [
                new() { Type = QuestionType.SingleChoice, Text = "Q1", Options = ["a", "b"], CorrectOptions = [1], Marks = 2 },
                new() { Type = QuestionType.MultipleChoice, Text = "Q2", Options = ["a", "b", "c"], CorrectOptions = [0, 2], Marks = 2 },
                new() { Type = QuestionType.Numeric, Text = "Q3", CorrectText = "72", Marks = 2 },
                new() { Type = QuestionType.ShortText, Text = "Q4", CorrectText = "HAVING|having clause", Marks = 2 }
            ]
        };
        edit?.Invoke(f);
        return f;
    }

    private static async Task<int> Publish(HttpClient staff, Action<AssessmentForm>? edit = null)
    {
        var id = await staff.PostAsJsonAsync("/api/v1/assessments", Form(edit), TestApp.Json).Read<int>();
        await staff.PostAsJsonAsync($"/api/v1/assessments/{id}/status", new { status = "Published" }).Ok();
        return id;
    }

    private static Task Answer(HttpClient c, AttemptDto t, string q, int[]? options = null, string? text = null) =>
        c.PutAsJsonAsync($"/api/v1/assessments/attempts/{t.Id}/answers", new SaveAnswerRequest { QuestionId = t.Questions.Single(x => x.Text == q).Id, SelectedOptions = [.. options ?? []], TextAnswer = text }).Ok();

    [Fact]
    public async Task Scores_every_question_type_with_negative_marking()
    {
        var staff = await app.Admin();
        var (student, _, _) = await app.Student(staff);
        var id = await Publish(staff);
        var t = await student.PostAsync($"/api/v1/assessments/{id}/start", null).Read<AttemptDto>();
        await Answer(student, t, "Q1", [0]);          // wrong: -1
        await Answer(student, t, "Q2", [2, 0]);       // right: +2
        await Answer(student, t, "Q3", text: "72.0"); // right: +2
        await Answer(student, t, "Q4", text: " Having  Clause "); // right: +2
        var r = await student.PostAsync($"/api/v1/assessments/attempts/{t.Id}/submit", null).Read<AttemptResultDto>();
        Assert.Equal((5.0, 8.0, true, true), (r.Score, r.MaxScore, r.Passed, r.AnswersRevealed));
        await student.PostAsync($"/api/v1/assessments/{id}/start", null).Fails(403);
        var report = await staff.Fetch<AssessmentReportDto>($"/api/v1/assessments/{id}/report");
        Assert.Equal((1, 100.0), (report.Submitted, report.PassRate));
        Assert.Equal(0, report.Questions[0].Correct);
    }

    [Fact]
    public async Task Answers_never_leak_before_the_last_attempt()
    {
        var staff = await app.Admin();
        var (student, _, _) = await app.Student(staff);
        var id = await Publish(staff, f => f.MaxAttempts = 2);
        var res = await student.PostAsync($"/api/v1/assessments/{id}/start", null);
        Assert.DoesNotContain("correct", (await res.Content.ReadAsStringAsync()).ToLower());
        var t = await Task.FromResult(res).Read<AttemptDto>();
        var first = await student.PostAsync($"/api/v1/assessments/attempts/{t.Id}/submit", null).Read<AttemptResultDto>();
        Assert.False(first.AnswersRevealed);
        Assert.All(first.Answers, a => Assert.Null(a.CorrectOptions));
        await student.GetAsync($"/api/v1/assessments/{id}").Fails(403);
    }

    [Fact]
    public async Task Refresh_resumes_the_same_attempt_and_others_cannot_open_it()
    {
        var staff = await app.Admin();
        var (student, _, _) = await app.Student(staff);
        var (other, _, _) = await app.Student(staff);
        var id = await Publish(staff);
        var t = await student.PostAsync($"/api/v1/assessments/{id}/start", null).Read<AttemptDto>();
        await Answer(student, t, "Q1", [1]);
        var again = await student.PostAsync($"/api/v1/assessments/{id}/start", null).Read<AttemptDto>();
        Assert.Equal(t.Id, again.Id);
        Assert.Equal([1], again.Questions.Single(q => q.Text == "Q1").SelectedOptions);
        await other.GetAsync($"/api/v1/assessments/attempts/{t.Id}").Fails(404);
        await other.PostAsync($"/api/v1/assessments/attempts/{t.Id}/submit", null).Fails(404);
    }

    [Fact]
    public async Task Late_answers_are_refused_and_saved_ones_still_count()
    {
        var staff = await app.Admin();
        var (student, _, _) = await app.Student(staff);
        var id = await Publish(staff);
        var t = await student.PostAsync($"/api/v1/assessments/{id}/start", null).Read<AttemptDto>();
        await Answer(student, t, "Q1", [1]);
        await app.ChangeDb(async db => (await db.Attempts.SingleAsync(a => a.Id == t.Id)).DueAt = DateTime.UtcNow.AddMinutes(-1));
        await student.PutAsJsonAsync($"/api/v1/assessments/attempts/{t.Id}/answers", new SaveAnswerRequest { QuestionId = t.Questions[0].Id }).Fails(409);
        Assert.Equal(2, (await student.Fetch<AttemptResultDto>($"/api/v1/assessments/attempts/{t.Id}/result")).Score);
    }

    [Fact]
    public async Task Drive_assessment_is_only_for_registered_candidates()
    {
        var staff = await app.Admin();
        var (inside, _, _) = await app.Student(staff);
        var (outside, _, _) = await app.Student(staff);
        var drive = await TestApp.OpenDrive(staff);
        await inside.PostAsync($"/api/v1/drives/{drive}/register", null).Ok();
        var id = await Publish(staff, f => f.DriveId = drive);
        await inside.PostAsync($"/api/v1/assessments/{id}/start", null).Ok();
        await outside.PostAsync($"/api/v1/assessments/{id}/start", null).Fails(403);
        Assert.DoesNotContain(await outside.Fetch<List<AssessmentSummaryDto>>("/api/v1/assessments"), a => a.Id == id);
    }

    [Fact]
    public async Task Questions_lock_after_an_attempt_but_settings_stay_editable()
    {
        var staff = await app.Admin();
        var (student, _, _) = await app.Student(staff);
        var id = await Publish(staff);
        await student.PostAsync($"/api/v1/assessments/{id}/start", null).Ok();
        var form = (await staff.Fetch<AssessmentDetailDto>($"/api/v1/assessments/{id}")).Form;
        form.Title = "Renamed";
        await staff.PutAsJsonAsync($"/api/v1/assessments/{id}", form, TestApp.Json).Ok();
        form.Questions[0].Marks = 9;
        await staff.PutAsJsonAsync($"/api/v1/assessments/{id}", form, TestApp.Json).Fails(409);
    }

    [Fact]
    public async Task Invalid_questions_are_explained()
    {
        var staff = await app.Admin();
        var body = Form(f => f.Questions[1].CorrectOptions = []);
        Assert.Contains("Question 2", await staff.PostAsJsonAsync("/api/v1/assessments", body, TestApp.Json).Fails(400));
    }
}
