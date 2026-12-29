using System.Net.Http.Json;
using CampusFlow.Api.Core;
using CampusFlow.Api.Services;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CampusFlow.Tests;

public class OfferTests(TestApp app) : IClassFixture<TestApp>
{
    private const string Offers = "/api/v1/offers";

    /// <summary>A drive on which the given students have been selected. Returns their registrations in order.</summary>
    private static async Task<(int Drive, int[] Regs)> Select(HttpClient staff, params HttpClient[] students)
    {
        var id = await TestApp.OpenDrive(staff, f => f.AllowPlacedStudents = true);
        var regs = new List<int>();
        foreach (var s in students)
        {
            await s.PostAsync($"/api/v1/drives/{id}/register", null).Ok();
            regs.Add((await s.Fetch<DriveDetailDto>($"/api/v1/drives/{id}")).MyRegistration!.Id);
        }
        await Move(staff, id, StageOutcome.Selected, [.. regs]).Ok();
        return (id, [.. regs]);
    }

    private static async Task<HttpResponseMessage> Move(HttpClient staff, int drive, StageOutcome outcome, params int[] regs) =>
        await staff.PostAsJsonAsync($"/api/v1/drives/{drive}/stage", new StageUpdateRequest { StageId = (await staff.Fetch<DriveDetailDto>($"/api/v1/drives/{drive}")).Stages[1].Id, Outcome = outcome, RegistrationIds = [.. regs] }, TestApp.Json);

    private static OfferForm Terms(double lpa = 12, double hours = 72) => new() { PackageLpa = lpa, RespondBy = DateTime.UtcNow.AddHours(hours), JoiningDate = DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(3) };
    private static Task<HttpResponseMessage> Issue(HttpClient staff, int drive, OfferForm terms, params int[] regs) => staff.PostAsJsonAsync($"{Offers}/drive/{drive}", new IssueOffersRequest { RegistrationIds = [.. regs], Offer = terms }, TestApp.Json);
    private static async Task<MyOfferDto> Mine(HttpClient c, int reg) => (await c.Fetch<List<MyOfferDto>>($"{Offers}/mine")).Single(o => o.RegistrationId == reg);
    private static async Task<HttpResponseMessage> Reply(HttpClient c, int reg, bool accept, int? version = null, string? reason = null) =>
        await c.PostAsJsonAsync($"{Offers}/{reg}/reply", new OfferReply { Accept = accept, Version = version ?? (await Mine(c, reg)).Offer.Version, Reason = reason });
    private static async Task<bool> Placed(HttpClient c) => (await c.Fetch<StudentProfileDto>("/api/v1/me/profile")).Placed;

    [Fact]
    public async Task Accepting_places_a_student_and_locks_pay()
    {
        var staff = await app.Admin();
        var (a, _, _) = await app.Student(staff);
        var (b, _, _) = await app.Student(staff);
        var (drive, regs) = await Select(staff, a, b);
        await Issue(staff, drive, Terms(hours: -1), regs).Fails(400);
        Assert.Equal(2, (await Issue(staff, drive, Terms(), regs).Read<CountDto>()).Count);
        await Issue(staff, drive, Terms(), regs[0]).Fails(409);
        Assert.Single((await a.Fetch<StudentDashboardDto>("/api/v1/me/dashboard")).OffersToAnswer);
        await b.PostAsJsonAsync($"{Offers}/{regs[0]}/reply", new OfferReply { Accept = true, Version = 1 }).Fails(404);
        await a.GetAsync($"{Offers}/drive/{drive}").Fails(403);

        await Reply(a, regs[0], true).Ok();
        await Reply(a, regs[0], false).Fails(409);
        Assert.True(await Placed(a));
        await staff.PutAsJsonAsync($"{Offers}/{regs[0]}", Terms(5)).Fails(409);
        var moved = Terms();
        moved.JoiningDate = moved.JoiningDate!.Value.AddDays(10);
        await staff.PutAsJsonAsync($"{Offers}/{regs[0]}", moved).Ok();
        var after = (await Mine(a, regs[0])).Offer;
        Assert.Equal((OfferStatus.Accepted, moved.JoiningDate), (after.Status, after.Terms.JoiningDate));

        Assert.Contains("has an offer", await Move(staff, drive, StageOutcome.Rejected, regs[0]).Fails(409));
        await staff.PostAsJsonAsync($"/api/v1/drives/{drive}/status", new { status = "Cancelled" }).Fails(409);
        Assert.Equal(1, (await staff.PostAsync($"{Offers}/drive/{drive}/remind", null).Read<CountDto>()).Count);
        await staff.GetAsync($"{Offers}/drive/{drive}/export").Ok();
    }

    [Fact]
    public async Task Declining_or_withdrawal_makes_a_student_eligible_again()
    {
        var staff = await app.Admin();
        var form = app.NewStudent("CIVIL");
        form.GraduationYear = 2031;
        var (a, _, _) = await app.Student(staff, form);
        var id = await TestApp.OpenDrive(staff, f => (f.Departments, f.GraduationYears) = ([], []));
        await a.PostAsync($"/api/v1/drives/{id}/register", null).Ok();
        var reg = (await a.Fetch<DriveDetailDto>($"/api/v1/drives/{id}")).MyRegistration!.Id;
        await Move(staff, id, StageOutcome.Selected, reg).Ok();
        var other = await TestApp.OpenDrive(staff, f => (f.Departments, f.GraduationYears) = ([], []));
        await Issue(staff, id, Terms(20), reg).Ok();
        await a.PostAsync($"/api/v1/drives/{other}/register", null).Fails(403);
        var stats = await staff.Fetch<AnalyticsDto>("/api/v1/admin/analytics?year=2031");
        Assert.Equal((1, 1, 0, 20d), (stats.Placed, stats.Offers, stats.OffersAccepted, stats.AveragePackage));

        await Reply(a, reg, false, reason: "Higher studies").Ok();
        Assert.False(await Placed(a));
        Assert.Equal("Higher studies", (await staff.Fetch<List<OfferCandidateDto>>($"{Offers}/drive/{id}")).Single().Offer!.DeclineReason);
        stats = await staff.Fetch<AnalyticsDto>("/api/v1/admin/analytics?year=2031");
        Assert.Equal((0, 0), (stats.Placed, stats.Offers));
        Assert.True((await a.Fetch<List<DriveSummaryDto>>("/api/v1/drives")).Single(d => d.Id == other).Eligible);
        await a.PostAsync($"/api/v1/drives/{other}/register", null).Ok();

        // A new offer can follow, and the officer can take it back.
        await Issue(staff, id, Terms(22), reg).Ok();
        await staff.PostAsync($"{Offers}/{reg}/withdraw", null).Ok();
        Assert.False(await Placed(a));
        await Reply(a, reg, true).Fails(409);
        await Move(staff, id, StageOutcome.Rejected, reg).Ok();
    }

    [Fact]
    public async Task A_student_answers_only_the_terms_they_saw_and_keeps_one_offer()
    {
        var staff = await app.Admin();
        var (a, _, _) = await app.Student(staff);
        var (d1, r1) = await Select(staff, a);
        var (d2, r2) = await Select(staff, a);
        await Issue(staff, d1, Terms(), r1).Ok();
        await Issue(staff, d2, Terms(), r2).Ok();
        var seen = (await Mine(a, r1[0])).Offer.Version;
        await staff.PutAsJsonAsync($"{Offers}/{r1[0]}", Terms(9)).Ok();
        Assert.Contains("has changed", await Reply(a, r1[0], true, seen).Fails(409));
        await Reply(a, r1[0], true).Ok();
        Assert.Contains("already accepted", await Reply(a, r2[0], true).Fails(409));
        await app.ChangeDb(db => db.Offers.Where(o => o.RegistrationId == r2[0]).ExecuteUpdateAsync(u => u.SetProperty(o => o.RespondBy, DateTime.UtcNow.AddMinutes(-1))));
        Assert.Contains("has passed", await Reply(a, r2[0], false).Fails(409));
        // An import cannot quietly undo an accepted offer either.
        var roll = (await staff.Fetch<List<OfferCandidateDto>>($"{Offers}/drive/{d1}")).Single().RollNumber;
        Assert.Equal(1, (await staff.Upload($"/api/v1/drives/{d1}/import?commit=true", $"Roll number,Stage,Outcome\n{roll},Interview,Rejected").Read<ImportResultDto>()).Failed);
    }

    [Fact]
    public async Task Letters_are_private_and_reminders_go_out_once()
    {
        var staff = await app.Admin();
        var (a, _, _) = await app.Student(staff);
        var (b, _, _) = await app.Student(staff);
        var (drive, regs) = await Select(staff, a, b);
        await Issue(staff, drive, Terms(), regs).Ok();
        var url = $"{Offers}/{regs[0]}/letter";
        await staff.Upload(url, "text", "a.pdf").Fails(400);
        await staff.Upload(url, "%PDF-1.4 letter", "a.pdf").Ok();
        Assert.Equal("a.pdf", (await Mine(a, regs[0])).Offer.LetterName);
        Assert.Equal("%PDF-1.4 letter", await a.GetStringAsync(url));
        await b.GetAsync(url).Fails(404);
        await a.Upload(url, "%PDF-1.4 forged", "a.pdf").Fails(403);

        async Task<int> Remind()
        {
            await using var scope = app.Services.CreateAsyncScope();
            await HousekeepingWorker.RunAsync(scope.ServiceProvider, app.Services.GetRequiredService<AppOptions>());
            return (await a.Fetch<NotificationListDto>("/api/v1/me/notifications")).Items.Count(n => n.Title.StartsWith("Reply to your offer"));
        }
        Assert.Equal(0, await Remind());
        await app.ChangeDb(db => db.Offers.Where(o => o.RegistrationId == regs[0]).ExecuteUpdateAsync(u => u.SetProperty(o => o.RespondBy, DateTime.UtcNow.AddHours(20))));
        Assert.Equal(1, await Remind());
        Assert.Equal(1, await Remind());

        await staff.DeleteAsync(url).Ok();
        await a.GetAsync(url).Fails(404);
        await staff.Upload(url, "%PDF-1.4 again", "a.pdf").Ok();
        await staff.PostAsync($"{Offers}/{regs[0]}/withdraw", null).Ok();
        await a.GetAsync(url).Fails(404);
        await Issue(staff, drive, Terms(), regs[0]).Ok();
        Assert.Null((await Mine(a, regs[0])).Offer.LetterName);
    }
}
