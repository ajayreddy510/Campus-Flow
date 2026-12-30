using System.Net.Http.Json;
using CampusFlow.Api.Core;
using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Shared;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CampusFlow.Tests;

public class DatabaseMoveTests(TestApp app) : IClassFixture<TestApp>
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("TEST_DATABASE_URL")?.TrimEnd('/');

    [Fact]
    public async Task Everything_moves_once_and_the_old_database_is_untouched()
    {
        if (string.IsNullOrEmpty(Server)) return; // Only PostgreSQL databases can be moved.
        var admin = await app.Admin();
        var (student, id, form) = await app.Student(admin);
        var drive = await TestApp.OpenDrive(admin);
        await student.PostAsync($"/api/v1/drives/{drive}/register", null).Ok();
        await student.PostAsync("/api/v1/me/resume", new MultipartFormDataContent { { new ByteArrayContent("%PDF-1.4 cv"u8.ToArray()), "file", "cv.pdf" } }).Ok();
        var old = await app.WithDb(db => Task.FromResult(db.Database.GetDbConnection().Database));
        var fresh = "cf_move_" + Guid.NewGuid().ToString("N");
        TestAppAt At(string? permanent, string? source = null) => new($"{Server}/{source ?? old}", permanent == null ? null : $"psql '{Server}/{permanent}'");
        var before = await app.WithDb(Counts);

        await using (var moved = At(fresh))
        {
            Assert.Equal(before.Select(c => c.Key == "Activity" ? c.Value + 1 : c.Value), (await moved.WithDb(Counts)).Values);
            // Existing sign-ins, passwords and files all work, and new records get new ids.
            student.DefaultRequestHeaders.TryGetValues("Authorization", out var token);
            var same = moved.CreateClient();
            same.DefaultRequestHeaders.Add("Authorization", token!);
            Assert.NotNull((await same.Fetch<DriveDetailDto>($"/api/v1/drives/{drive}")).MyRegistration);
            Assert.Equal("%PDF-1.4 cv", await same.GetStringAsync("/api/v1/me/resume"));
            var there = await moved.Admin();
            Assert.Contains((await there.Fetch<PagedResult<ActivityDto>>("/api/v1/admin/activity")).Items, l => l.Detail.StartsWith("Moved to the permanent database: 1 students"));
            await there.PostAsJsonAsync("/api/v1/admin/students", new StudentForm { FullName = "After", Email = "after@test.edu", RollNumber = "AFTER", Department = "CSE", GraduationYear = 2027 }).Ok();
            await TestApp.OpenDrive(there);
        }
        Assert.Equal(before, await app.WithDb(Counts));

        // Later starts use the new database as it is, even when the old one has been deleted.
        await using (var again = At(fresh, "gone_" + fresh)) Assert.Equal(2, await again.WithDb(db => db.Students.CountAsync()));
        // An empty new database with no reachable source must stop the start, not open an empty site.
        // Not disposed, because closing an app that never started throws the same error again.
        var broken = At("cf_none_" + Guid.NewGuid().ToString("N"), "gone_" + fresh);
        Assert.Contains("cannot be reached", Assert.Throws<InvalidOperationException>(() => broken.CreateClient()).Message);
    }

    private static async Task<SortedDictionary<string, long>> Counts(AppDbContext db)
    {
        var counts = new SortedDictionary<string, long>(StringComparer.Ordinal);
        await using var c = new NpgsqlConnection(db.Database.GetConnectionString());
        await c.OpenAsync();
        foreach (var t in db.Model.GetEntityTypes().Select(t => t.GetTableName()!))
        {
            // Signing in adds rows here on both sides.
            if (t == "RefreshTokens") continue;
            await using var cmd = new NpgsqlCommand($"SELECT count(*) FROM \"{t}\"", c);
            counts[t] = (long)(await cmd.ExecuteScalarAsync())!;
        }
        return counts;
    }

    private class TestAppAt(string source, string? permanent) : TestApp
    {
        protected override void ConfigureWebHost(IWebHostBuilder b)
        {
            base.ConfigureWebHost(b);
            b.UseSetting("DATABASE_URL", source);
            if (permanent != null) b.UseSetting("PERMANENT_DATABASE_URL", permanent);
        }
    }

    [Theory]
    [InlineData("psql 'postgresql://me:p%40ss@ep-cool-1-pooler.ap-southeast-1.aws.neon.tech/neondb?sslmode=require&channel_binding=require'", "ep-cool-1.ap-southeast-1.aws.neon.tech")]
    [InlineData(" postgresql://me:p%40ss@db-pooler.example.com/neondb?sslmode=require ", "db-pooler.example.com")]
    public void Pasted_addresses_are_understood(string pasted, string host)
    {
        var c = new NpgsqlConnectionStringBuilder(DatabaseSetup.ToConnectionString(pasted));
        Assert.Equal((host, "neondb", "me", "p@ss", SslMode.Require), (c.Host, c.Database, c.Username, c.Password, c.SslMode));
    }

    [Fact]
    public void Background_checks_rest_while_nobody_uses_the_site()
    {
        var (use, now) = (new SiteUse(), DateTime.UtcNow);
        Assert.True(use.ShouldRun(now, now.AddMinutes(1)));
        Assert.False(use.ShouldRun(now, now.AddMinutes(5)));
        Assert.True(use.ShouldRun(now, now.AddMinutes(31)));
    }
}
