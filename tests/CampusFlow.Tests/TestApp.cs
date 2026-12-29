using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CampusFlow.Api.Data;
using CampusFlow.Shared;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CampusFlow.Tests;

/// <summary>
/// Runs the real API against a throwaway database: SQLite by default,
/// or PostgreSQL when TEST_DATABASE_URL points at a server where databases can be created.
/// </summary>
public class TestApp : WebApplicationFactory<Program>
{
    public const string Password = "Campus@123";
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private readonly string _name = $"cf_test_{Guid.NewGuid():N}";
    private int _counter;

    protected override void ConfigureWebHost(IWebHostBuilder b)
    {
        b.UseEnvironment("Development");
        b.UseSetting("SEED_DEMO_DATA", "false");
        b.UseSetting("DISABLE_WORKERS", "true");
        b.UseSetting("AUTH_RATE_LIMIT", "100000");
        b.UseSetting("ADMIN_EMAIL", "admin@test.edu");
        b.UseSetting("ADMIN_PASSWORD", Password);
        var pg = Environment.GetEnvironmentVariable("TEST_DATABASE_URL");
        if (string.IsNullOrEmpty(pg)) b.UseSetting("SQLITE_PATH", Path.Combine(Path.GetTempPath(), _name + ".db"));
        else b.UseSetting("DATABASE_URL", $"{pg.TrimEnd('/')}/{_name}");
    }

    public async Task<T> WithDb<T>(Func<AppDbContext, Task<T>> run)
    {
        await using var scope = Services.CreateAsyncScope();
        return await run(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    public Task ChangeDb(Func<AppDbContext, Task> change) => WithDb(async db => { await change(db); await db.SaveChangesAsync(); return 0; });

    public async Task<HttpClient> SignIn(string email, string password = Password)
    {
        var client = CreateClient();
        var auth = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest { Email = email, Password = password }).Read<AuthResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return client;
    }

    public Task<HttpClient> Admin() => SignIn("admin@test.edu");

    public StudentForm NewStudent(string department = "CSE", double cgpa = 8, int backlogs = 0)
    {
        var n = Interlocked.Increment(ref _counter);
        return new() { FullName = $"Student {n}", Email = $"s{n}@test.edu", RollNumber = $"R{n:000}", Department = department, GraduationYear = 2027, Cgpa = cgpa, TenthPercent = 80, TwelfthPercent = 80, ActiveBacklogs = backlogs };
    }

    /// <summary>Creates a student through the API, follows the activation link and returns a signed-in client.</summary>
    public async Task<(HttpClient Client, int Id, StudentForm Form)> Student(HttpClient staff, StudentForm? form = null)
    {
        form ??= NewStudent();
        var link = await staff.PostAsJsonAsync("/api/v1/admin/students", form).Read<AccountLinkDto>();
        return (await Activate(link), await WithDb(db => db.Users.Where(u => u.Email == form.Email).Select(u => u.Id).SingleAsync()), form);
    }

    public async Task<HttpClient> Activate(AccountLinkDto link)
    {
        var client = CreateClient();
        var token = link.Link.Split("token=")[1];
        var auth = await client.PostAsJsonAsync("/api/v1/auth/set-password", new SetPasswordRequest { Token = token, Password = Password, ConfirmPassword = Password }).Read<AuthResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return client;
    }

    public static DriveForm DriveForm(Action<DriveForm>? edit = null)
    {
        var f = new DriveForm
        {
            CompanyName = "Acme", RoleTitle = "Engineer", Description = "Build things", MinCgpa = 7, Departments = ["CSE"], GraduationYears = [2027], PackageLpa = 10,
            RegistrationDeadline = DateTime.UtcNow.AddDays(3), Stages = [new() { Name = "Online test" }, new() { Name = "Interview" }]
        };
        edit?.Invoke(f);
        return f;
    }

    public static async Task<int> OpenDrive(HttpClient staff, Action<DriveForm>? edit = null)
    {
        var id = await staff.PostAsJsonAsync("/api/v1/drives", DriveForm(edit)).Read<int>();
        await staff.PostAsJsonAsync($"/api/v1/drives/{id}/status", new { status = "Open" }).Ok();
        return id;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            try { WithDb(db => db.Database.EnsureDeletedAsync()).GetAwaiter().GetResult(); } catch (ObjectDisposedException) { }
        }
        base.Dispose(disposing);
    }
}

public static class HttpHelpers
{
    public static async Task Ok(this Task<HttpResponseMessage> call)
    {
        var res = await call;
        Assert.True(res.IsSuccessStatusCode, $"{(int)res.StatusCode}: {await res.Content.ReadAsStringAsync()}");
    }

    public static async Task<T> Read<T>(this Task<HttpResponseMessage> call)
    {
        await call.Ok();
        return (await (await call).Content.ReadFromJsonAsync<T>(TestApp.Json))!;
    }

    public static Task<T> Fetch<T>(this HttpClient client, string url) => client.GetAsync(url).Read<T>();

    public static async Task<string> Fails(this Task<HttpResponseMessage> call, int status)
    {
        var res = await call;
        var text = await res.Content.ReadAsStringAsync();
        Assert.True((int)res.StatusCode == status, $"Expected {status}, got {(int)res.StatusCode}: {text}");
        return text;
    }

    public static Task<HttpResponseMessage> Upload(this HttpClient client, string url, string csv, string name = "file.csv") =>
        client.PostAsync(url, new MultipartFormDataContent { { new StringContent(csv), "file", name } });
}
