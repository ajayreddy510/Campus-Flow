using System.Net.Http.Json;
using CampusFlow.Api.Data;
using CampusFlow.Shared;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Tests;

public class TrainingTests(TestApp app) : IClassFixture<TestApp>
{
    private const string Url = "/api/v1/training";

    private static CourseForm Form(Action<CourseForm>? edit = null)
    {
        var f = new CourseForm
        {
            Title = "SQL basics", Topic = "dbms",
            Lessons = [new() { Title = "Joins", VideoUrl = "https://youtu.be/abcdefghijk?t=4", DurationSeconds = 100 }, new() { Title = "Reading", Notes = "Read this" }]
        };
        edit?.Invoke(f);
        return f;
    }

    private static async Task<int> Publish(HttpClient staff, Action<CourseForm>? edit = null)
    {
        var id = await staff.PostAsJsonAsync(Url, Form(edit)).Read<int>();
        await staff.PostAsJsonAsync($"{Url}/{id}/status", new { status = "Published" }).Ok();
        return id;
    }

    private static Task<LessonProgressDto> Watch(HttpClient c, int lesson, double position, double played, double duration = 100) =>
        c.PostAsJsonAsync($"{Url}/lessons/{lesson}/progress", new LessonProgressRequest { Position = position, Played = played, Duration = duration }).Read<LessonProgressDto>();

    /// <summary>Pretends the last report was a while ago, so tests need not wait.</summary>
    private Task Wait(int student, int seconds) => app.ChangeDb(db => db.LessonProgress.Where(p => p.StudentId == student).ExecuteUpdateAsync(s => s.SetProperty(p => p.UpdatedAt, DateTime.UtcNow.AddSeconds(-seconds))));

    [Theory]
    [InlineData("https://www.youtube.com/watch?list=x&v=abcdefghijk", "https://www.youtube.com/watch?v=abcdefghijk")]
    [InlineData("https://youtu.be/abcdefghijk?si=1", "https://www.youtube.com/watch?v=abcdefghijk")]
    [InlineData("https://m.youtube.com/shorts/abcdefghijk", "https://www.youtube.com/watch?v=abcdefghijk")]
    [InlineData("https://cdn.test.edu/a/Intro.MP4?key=1", "https://cdn.test.edu/a/Intro.MP4?key=1")]
    [InlineData("http://cdn.test.edu/a.mp4", null)]
    [InlineData("https://www.youtube.com/playlist?list=x", null)]
    [InlineData("https://notyoutube.com/watch?v=abcdefghijk", null)]
    [InlineData("javascript:alert(1)//.mp4", null)]
    public void Recognises_video_links(string url, string? expected) => Assert.Equal(expected, VideoLink.Normalise(url));

    [Fact]
    public async Task Watching_completes_a_lesson_but_skipping_does_not()
    {
        var staff = await app.Admin();
        var (student, sid, _) = await app.Student(staff);
        var id = await Publish(staff);
        var learn = await student.Fetch<LearnDto>($"{Url}/{id}/learn");
        var (video, reading) = (learn.Lessons[0].Id, learn.Lessons[1].Id);

        Assert.Equal(30, (await Watch(student, video, 30, 30)).Furthest);
        await Wait(sid, 60);
        var skipped = await Watch(student, video, 99, 4);
        Assert.Equal((99, 30, false), (skipped.Position, skipped.Furthest, skipped.Completed));
        // Claiming more play time than has passed does not help either.
        Assert.False((await Watch(student, video, 95, 95)).Completed);
        await Wait(sid, 60);
        // The officer's duration is used, not a shorter one sent by the browser.
        Assert.False((await Watch(student, video, 60, 30, duration: 60)).Completed);
        await Wait(sid, 60);
        Assert.True((await Watch(student, video, 91, 31)).Completed);

        await student.PostAsync($"{Url}/lessons/{video}/complete", null).Fails(400);
        Assert.True((await student.PostAsync($"{Url}/lessons/{reading}/complete", null).Read<LessonProgressDto>()).Completed);
        var course = (await student.Fetch<List<CourseSummaryDto>>(Url)).Single(c => c.Id == id);
        Assert.Equal((2, true), (course.LessonsDone, course.Completed));
        var row = (await staff.Fetch<CourseReportDto>($"{Url}/{id}/report")).Rows.Single(r => r.StudentId == sid);
        Assert.Equal((2, true), (row.LessonsDone, row.Completed));
        await staff.GetAsync($"{Url}/{id}/report/export").Ok();
        await staff.DeleteAsync($"{Url}/{id}").Fails(409);
    }

    [Fact]
    public async Task Only_the_chosen_audience_sees_and_hears_about_a_course()
    {
        var staff = await app.Admin();
        var (cse, _, _) = await app.Student(staff);
        var (mech, mechId, _) = await app.Student(staff, app.NewStudent("MECH"));
        var id = await Publish(staff, f => (f.Title, f.Departments) = ("Only CSE", ["CSE"]));
        var lesson = (await cse.Fetch<LearnDto>($"{Url}/{id}/learn")).Lessons[0].Id;
        await mech.GetAsync($"{Url}/{id}/learn").Fails(404);
        await mech.PostAsJsonAsync($"{Url}/lessons/{lesson}/progress", new LessonProgressRequest()).Fails(404);
        Assert.Contains((await cse.Fetch<NotificationListDto>("/api/v1/me/notifications")).Items, n => n.Title == "New training: Only CSE");
        Assert.DoesNotContain((await mech.Fetch<NotificationListDto>("/api/v1/me/notifications")).Items, n => n.Title.Contains("Only CSE"));
        Assert.DoesNotContain((await staff.Fetch<CourseReportDto>($"{Url}/{id}/report")).Rows, r => r.StudentId == mechId);

        var drive = await TestApp.OpenDrive(staff);
        var forDrive = await Publish(staff, f => f.DriveId = drive);
        await cse.GetAsync($"{Url}/{forDrive}/learn").Fails(404);
        await cse.PostAsync($"/api/v1/drives/{drive}/register", null).Ok();
        Assert.StartsWith("Prepares you for", (await cse.Fetch<List<CourseSummaryDto>>(Url)).Single(c => c.Id == forDrive).Reason);
    }

    [Fact]
    public async Task Students_cannot_manage_courses_and_drafts_stay_hidden()
    {
        var staff = await app.Admin();
        var (student, _, _) = await app.Student(staff);
        var id = await staff.PostAsJsonAsync(Url, Form()).Read<int>();
        await student.GetAsync($"{Url}/{id}/learn").Fails(404);
        await student.GetAsync($"{Url}/{id}").Fails(403);
        await student.GetAsync($"{Url}/{id}/report").Fails(403);
        await student.PostAsJsonAsync(Url, Form()).Fails(403);
        await staff.GetAsync($"{Url}/{id}/learn").Fails(403);
        await staff.DeleteAsync($"{Url}/{id}").Ok();
    }

    [Fact]
    public async Task Weak_results_recommend_the_matching_course()
    {
        var staff = await app.Admin();
        var (student, sid, _) = await app.Student(staff);
        var quiz = await staff.PostAsJsonAsync("/api/v1/assessments", new AssessmentForm { Title = "SQL quiz", PassPercent = 50, Questions = [new() { Text = "Q", Options = ["a", "b"], CorrectOptions = [1] }] }, TestApp.Json).Read<int>();
        await staff.PostAsJsonAsync($"/api/v1/assessments/{quiz}/status", new { status = "Published" }).Ok();
        var byTest = await Publish(staff, f => (f.AssessmentId, f.Topic) = (quiz, "other"));
        var byInterview = await Publish(staff, f => f.Topic = "web");
        async Task<string?> Reason(int id) => (await student.Fetch<List<CourseSummaryDto>>(Url)).Single(c => c.Id == id).Reason;
        Assert.Null(await Reason(byTest));

        var t = await student.PostAsync($"/api/v1/assessments/{quiz}/start", null).Read<AttemptDto>();
        await student.PostAsync($"/api/v1/assessments/attempts/{t.Id}/submit", null).Ok();
        Assert.Equal("You scored 0% in SQL quiz", await Reason(byTest));
        Assert.Equal(byTest, (await student.Fetch<List<CourseSummaryDto>>(Url))[0].Id);
        var test = (await student.Fetch<LearnDto>($"{Url}/{byTest}/learn")).Test!;
        Assert.Equal((0.0, false), (test.BestPercent, test.Passed));

        Assert.Null(await Reason(byInterview));
        await app.ChangeDb(db => { db.Interviews.Add(new() { StudentId = sid, TrackId = "web", CompletedAt = DateTime.UtcNow, OverallScore = 3.5 }); return Task.CompletedTask; });
        Assert.Contains("3.5 out of 10", await Reason(byInterview));
    }

    [Fact]
    public async Task Editing_keeps_progress_unless_the_video_changes()
    {
        var staff = await app.Admin();
        var (student, _, _) = await app.Student(staff);
        var id = await Publish(staff);
        var lesson = (await student.Fetch<LearnDto>($"{Url}/{id}/learn")).Lessons[0].Id;
        await Watch(student, lesson, 20, 20);
        var form = (await staff.Fetch<CourseDetailDto>($"{Url}/{id}")).Form;
        form.Lessons.Reverse();
        form.Lessons[1].Title = "Joins, revised";
        await staff.PutAsJsonAsync($"{Url}/{id}", form).Ok();
        var moved = (await student.Fetch<LearnDto>($"{Url}/{id}/learn")).Lessons[1];
        Assert.Equal((lesson, "Joins, revised", 20), (moved.Id, moved.Title, moved.Progress!.Furthest));
        form.Lessons[1].VideoUrl = "https://youtu.be/ABCDEFGHIJK";
        await staff.PutAsJsonAsync($"{Url}/{id}", form).Ok();
        Assert.Null((await student.Fetch<LearnDto>($"{Url}/{id}/learn")).Lessons[1].Progress);
        form.Lessons = [];
        await staff.PutAsJsonAsync($"{Url}/{id}", form).Fails(400);
    }

    [Fact]
    public async Task Invalid_lessons_are_explained_and_reminders_skip_finishers()
    {
        var staff = await app.Admin();
        Assert.Contains("Lesson 1", await staff.PostAsJsonAsync(Url, Form(f => f.Lessons[0].VideoUrl = "https://example.com/page")).Fails(400));
        Assert.Contains("Lesson 2", await staff.PostAsJsonAsync(Url, Form(f => f.Lessons[1].Notes = " ")).Fails(400));
        Assert.Contains("Lesson 1", await staff.PostAsJsonAsync(Url, Form(f => f.Lessons[0].ResourceUrl = "javascript:alert(1)")).Fails(400));

        var (done, _, _) = await app.Student(staff, app.NewStudent("CIVIL"));
        await app.Student(staff, app.NewStudent("CIVIL"));
        var id = await Publish(staff, f => { f.Departments = ["CIVIL"]; f.Lessons.RemoveAt(0); });
        var lesson = (await done.Fetch<LearnDto>($"{Url}/{id}/learn")).Lessons[0].Id;
        await done.PostAsync($"{Url}/lessons/{lesson}/complete", null).Ok();
        Assert.Equal(1, (await staff.PostAsync($"{Url}/{id}/remind", null).Read<CountDto>()).Count);
        await staff.PostAsync($"{Url}/{id}/remind", null).Fails(409);
    }

    [Fact]
    public async Task Older_local_database_files_gain_the_training_tables()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cf_old_{Guid.NewGuid():N}.db");
        AppDbContext Open() => new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={path}").Options);
        try
        {
            await using (var db = Open())
            {
                await db.Database.EnsureCreatedAsync();
                db.Secrets.Add(new() { Name = "keep", Value = "me" });
                await db.SaveChangesAsync();
                await db.Database.ExecuteSqlRawAsync("DROP TABLE \"LessonProgress\"; DROP TABLE \"Lessons\"; DROP TABLE \"Courses\";");
            }
            await using (var db = Open())
            {
                await DatabaseSetup.PrepareAsync(db);
                Assert.Equal((0, 1), (await db.LessonProgress.CountAsync(), await db.Secrets.CountAsync()));
            }
        }
        finally { SqliteConnection.ClearAllPools(); File.Delete(path); }
    }
}
