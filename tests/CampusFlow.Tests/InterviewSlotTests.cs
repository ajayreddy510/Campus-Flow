using System.IO.Compression;
using System.Net.Http.Json;
using CampusFlow.Api.Core;
using CampusFlow.Api.Services;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CampusFlow.Tests;

public class InterviewSlotTests(TestApp app) : IClassFixture<TestApp>
{
    private static int _room;
    private static string Room() => $"Room {Interlocked.Increment(ref _room)}";

    /// <summary>An open drive whose given students are shortlisted for the interview.</summary>
    private static async Task<(string Url, int Stage, List<CandidateDto> Candidates)> Shortlist(HttpClient staff, params HttpClient[] students)
    {
        var id = await TestApp.OpenDrive(staff);
        var url = $"/api/v1/drives/{id}";
        foreach (var s in students) await s.PostAsync($"{url}/register", null).Ok();
        var stage = (await staff.Fetch<DriveDetailDto>(url)).Stages[1].Id;
        var candidates = await staff.Fetch<List<CandidateDto>>($"{url}/candidates");
        await Move(staff, url, stage, StageOutcome.Shortlisted, [.. candidates.Select(c => c.RegistrationId)]);
        return (url, stage, candidates);
    }

    private static Task Move(HttpClient staff, string url, int stage, StageOutcome outcome, params int[] ids) =>
        staff.PostAsJsonAsync($"{url}/stage", new StageUpdateRequest { StageId = stage, Outcome = outcome, RegistrationIds = [.. ids] }, TestApp.Json).Ok();

    private static SlotBatchForm Batch(int stage, string places, double inHours = 48, int count = 2) =>
        new() { StageId = stage, StartsAt = DateTime.UtcNow.AddHours(inHours), DurationMinutes = 30, GapMinutes = 10, PerPanel = count, Places = places };

    private static Task<MyInterviewDto> Mine(HttpClient c, string url) => c.Fetch<MyInterviewDto>($"{url}/interviews/mine");
    private static Task<HttpResponseMessage> Book(HttpClient c, string url, int slot) => c.PostAsync($"{url}/interviews/{slot}/book", null);
    private static async Task<List<string>> Titles(HttpClient c) => (await c.Fetch<NotificationListDto>("/api/v1/me/notifications")).Items.Select(n => n.Title).ToList();

    [Fact]
    public async Task Candidate_books_moves_and_cancels_an_interview()
    {
        var staff = await app.Admin();
        var (a, _, _) = await app.Student(staff);
        var (outsider, _, _) = await app.Student(staff);
        var (url, stage, _) = await Shortlist(staff, a);
        Assert.Null((await Mine(a, url)).StageName);
        Assert.Equal(4, (await staff.PostAsJsonAsync($"{url}/interviews", Batch(stage, $"{Room()}\n {Room()} \n")).Read<CountDto>()).Count);
        Assert.Contains("Choose your interview time: Acme", await Titles(a));
        Assert.Single((await a.Fetch<StudentDashboardDto>("/api/v1/me/dashboard")).InterviewsToBook);

        var mine = await Mine(a, url);
        Assert.Equal(2, mine.Free.Count);
        await Book(outsider, url, mine.Free[0].Id).Fails(403);
        await Book(a, url, mine.Free[0].Id).Ok();
        await Book(a, url, mine.Free[1].Id).Ok();
        var after = await Mine(a, url);
        Assert.Equal((mine.Free[1].Id, true), (after.Booked!.Id, after.Booked.CanChange));
        Assert.Single((await staff.Fetch<List<InterviewSlotDto>>($"{url}/interviews")), s => s.RegistrationId != null);
        var dashboard = await a.Fetch<StudentDashboardDto>("/api/v1/me/dashboard");
        Assert.Empty(dashboard.InterviewsToBook);
        Assert.Contains(dashboard.Upcoming, u => u.At == after.Booked.StartsAt);

        await a.PostAsync($"{url}/interviews/{after.Booked.Id}/cancel", null).Ok();
        Assert.Null((await Mine(a, url)).Booked);
        await staff.GetAsync($"{url}/interviews/export").Ok();
        await a.GetAsync($"{url}/interviews").Fails(403);
    }

    [Fact]
    public async Task Only_one_candidate_gets_a_contested_time_and_the_other_keeps_theirs()
    {
        var staff = await app.Admin();
        var (a, _, _) = await app.Student(staff);
        var (b, _, _) = await app.Student(staff);
        var (url, stage, _) = await Shortlist(staff, a, b);
        await staff.PostAsJsonAsync($"{url}/interviews", Batch(stage, Room())).Ok();
        var free = (await Mine(a, url)).Free;
        await Book(b, url, free[1].Id).Ok();

        var results = await Task.WhenAll(Book(a, url, free[0].Id), Book(b, url, free[0].Id));
        Assert.Equal([200, 409], results.Select(r => (int)r.StatusCode).Order());
        var slots = await staff.Fetch<List<InterviewSlotDto>>($"{url}/interviews");
        Assert.NotNull(slots.Single(s => s.Id == free[0].Id).RegistrationId);
        if ((int)results[1].StatusCode == 409) Assert.Equal(free[1].Id, (await Mine(b, url)).Booked!.Id);
    }

    [Fact]
    public async Task Parallel_panels_share_a_time_until_all_are_taken()
    {
        var staff = await app.Admin();
        var students = new List<HttpClient>();
        for (var i = 0; i < 3; i++) students.Add((await app.Student(staff)).Client);
        var (url, stage, _) = await Shortlist(staff, [.. students]);
        await staff.PostAsJsonAsync($"{url}/interviews", Batch(stage, $"{Room()}\n{Room()}", count: 1)).Ok();
        var slot = (await Mine(students[0], url)).Free.Single().Id;
        await Book(students[0], url, slot).Ok();
        await Book(students[1], url, slot).Ok();
        await Book(students[2], url, slot).Fails(409);
        Assert.NotEqual((await Mine(students[0], url)).Booked!.Place, (await Mine(students[1], url)).Booked!.Place);
    }

    [Fact]
    public async Task A_student_cannot_hold_two_interviews_at_the_same_time()
    {
        var staff = await app.Admin();
        var (a, _, _) = await app.Student(staff);
        var (url1, stage1, _) = await Shortlist(staff, a);
        var (url2, stage2, _) = await Shortlist(staff, a);
        await staff.PostAsJsonAsync($"{url1}/interviews", Batch(stage1, Room(), count: 1)).Ok();
        await staff.PostAsJsonAsync($"{url2}/interviews", Batch(stage2, Room(), 48.2, 1)).Ok();
        await Book(a, url1, (await Mine(a, url1)).Free[0].Id).Ok();
        Assert.Contains("another interview", await Book(a, url2, (await Mine(a, url2)).Free[0].Id).Fails(409));
    }

    [Fact]
    public async Task Officers_assign_remove_and_cannot_double_book_a_room()
    {
        var staff = await app.Admin();
        var (a, _, _) = await app.Student(staff);
        var (url, stage, candidates) = await Shortlist(staff, a);
        var room = Room();
        await staff.PostAsJsonAsync($"{url}/interviews", Batch(stage, room)).Ok();
        await staff.PostAsJsonAsync($"{url}/interviews", Batch(stage, room, 48.4)).Fails(409);
        await staff.PostAsJsonAsync($"{url}/interviews", Batch(stage, Room(), -1)).Fails(400);
        await staff.PostAsJsonAsync($"{url}/interviews", Batch(stage, "a\nb\nc", count: 100)).Fails(400);

        var slot = (await staff.Fetch<List<InterviewSlotDto>>($"{url}/interviews"))[0].Id;
        await staff.PostAsJsonAsync($"{url}/interviews/{slot}/assign", new AssignSlotRequest { RegistrationId = candidates[0].RegistrationId }).Ok();
        Assert.Equal(room, (await Mine(a, url)).Booked!.Place);
        var form = (await staff.Fetch<DriveDetailDto>(url)).Drive;
        form.Stages.RemoveAt(1);
        await staff.PutAsJsonAsync(url, form, TestApp.Json).Fails(409);
        await staff.DeleteAsync($"{url}/interviews/{slot}").Ok();
        Assert.Contains("Interview time removed: Acme", await Titles(a));
        Assert.Equal(1, (await staff.PostAsync($"{url}/interviews/remind?stageId={stage}", null).Read<CountDto>()).Count);
    }

    [Fact]
    public async Task Late_changes_are_refused_and_a_rejection_frees_the_time()
    {
        var staff = await app.Admin();
        var (a, _, _) = await app.Student(staff);
        var (url, stage, candidates) = await Shortlist(staff, a);
        await staff.PostAsJsonAsync($"{url}/interviews", Batch(stage, Room(), 1, 3)).Ok();
        var free = (await Mine(a, url)).Free;
        await Book(a, url, free[0].Id).Ok();
        Assert.False((await Mine(a, url)).Booked!.CanChange);
        await Book(a, url, free[1].Id).Fails(409);
        await a.PostAsync($"{url}/interviews/{free[0].Id}/cancel", null).Fails(409);
        await Move(staff, url, stage, StageOutcome.Rejected, candidates[0].RegistrationId);
        Assert.All(await staff.Fetch<List<InterviewSlotDto>>($"{url}/interviews"), s => Assert.Null(s.RegistrationId));
        Assert.Null((await Mine(a, url)).StageName);
    }

    [Fact]
    public async Task A_reminder_goes_out_once_in_the_last_day()
    {
        var staff = await app.Admin();
        var (a, _, _) = await app.Student(staff);
        var (url, stage, _) = await Shortlist(staff, a);
        await staff.PostAsJsonAsync($"{url}/interviews", Batch(stage, Room())).Ok();
        var slot = (await Mine(a, url)).Free[0].Id;
        await Book(a, url, slot).Ok();
        async Task<int> Remind()
        {
            await using var scope = app.Services.CreateAsyncScope();
            await HousekeepingWorker.RunAsync(scope.ServiceProvider, app.Services.GetRequiredService<AppOptions>());
            return (await Titles(a)).Count(t => t == "Interview soon: Acme");
        }
        Assert.Equal(0, await Remind());
        await app.ChangeDb(db => db.InterviewSlots.Where(s => s.Id == slot).ExecuteUpdateAsync(u => u.SetProperty(s => s.StartsAt, DateTime.UtcNow.AddHours(20))));
        Assert.Equal(1, await Remind());
        Assert.Equal(1, await Remind());
    }

    [Fact]
    public async Task Resumes_are_checked_stored_and_shared_with_officers_only()
    {
        var staff = await app.Admin();
        var (a, aid, form) = await app.Student(staff);
        var (b, _, _) = await app.Student(staff);
        const string me = "/api/v1/me/resume";
        await a.Upload(me, "not a pdf", "cv.pdf").Fails(400);
        await a.Upload(me, "%PDF-" + new string('x', ResumeFileDto.MaxBytes), "cv.pdf").Fails(400);
        await a.GetAsync(me).Fails(404);
        await a.Upload(me, "%PDF-1.4 first", "cv.pdf").Ok();
        await a.Upload(me, "%PDF-1.4 second", "cv2.pdf").Ok();
        Assert.Equal("cv2.pdf", (await a.Fetch<StudentProfileDto>("/api/v1/me/profile")).Resume!.FileName);

        await b.GetAsync($"/api/v1/admin/students/{aid}/resume").Fails(403);
        var res = await staff.GetAsync($"/api/v1/admin/students/{aid}/resume");
        Assert.Equal("%PDF-1.4 second", await res.Content.ReadAsStringAsync());
        Assert.Equal("attachment", res.Content.Headers.ContentDisposition!.DispositionType);

        var (url, _, candidates) = await Shortlist(staff, a, b);
        Assert.True((await staff.Fetch<List<CandidateDto>>($"{url}/candidates")).Single(c => c.StudentId == aid).HasResumeFile);
        await b.GetAsync($"{url}/candidates/resumes").Fails(403);
        using var zip = new ZipArchive(await (await staff.GetAsync($"{url}/candidates/resumes")).Content.ReadAsStreamAsync());
        Assert.Equal($"{form.RollNumber} {form.FullName}.pdf", Assert.Single(zip.Entries).Name);
        await a.DeleteAsync(me).Ok();
        await staff.GetAsync($"{url}/candidates/resumes").Fails(409);
    }
}
