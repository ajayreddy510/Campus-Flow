using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Tests;

public class AuthTests(TestApp app) : IClassFixture<TestApp>
{
    [Fact]
    public async Task Tokens_are_RS256_and_match_the_published_key()
    {
        var client = app.CreateClient();
        var auth = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest { Email = "ADMIN@test.edu", Password = TestApp.Password }).Read<AuthResponse>();
        var header = JsonDocument.Parse(Microsoft.IdentityModel.Tokens.Base64UrlEncoder.Decode(auth.AccessToken.Split('.')[0])).RootElement;
        var jwks = await client.Fetch<JsonElement>("/.well-known/jwks.json");
        var key = jwks.GetProperty("keys")[0];
        Assert.Equal("RS256", header.GetProperty("alg").GetString());
        Assert.Equal(key.GetProperty("kid").GetString(), header.GetProperty("kid").GetString());
        Assert.False(key.TryGetProperty("d", out _));
    }

    [Fact]
    public async Task Requests_without_a_valid_token_are_rejected()
    {
        var client = app.CreateClient();
        await client.GetAsync("/api/v1/drives").Fails(401);
        var good = (await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest { Email = "admin@test.edu", Password = TestApp.Password }).Read<AuthResponse>()).AccessToken;
        var parts = good.Split('.');
        var forged = Microsoft.IdentityModel.Tokens.Base64UrlEncoder.Encode("""{"alg":"none","typ":"JWT"}""") + "." + parts[1] + ".";
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", forged);
        await client.GetAsync("/api/v1/drives").Fails(401);
    }

    [Fact]
    public async Task Activation_link_works_once()
    {
        var admin = await app.Admin();
        var link = await admin.PostAsJsonAsync("/api/v1/admin/students", app.NewStudent()).Read<AccountLinkDto>();
        var token = link.Link.Split("token=")[1];
        Assert.True((await app.CreateClient().Fetch<TokenInfoDto>($"/api/v1/auth/link?token={token}")).IsActivation);
        await app.Activate(link);
        await app.CreateClient().PostAsJsonAsync("/api/v1/auth/set-password", new SetPasswordRequest { Token = token, Password = "Another@123", ConfirmPassword = "Another@123" }).Fails(400);
    }

    [Fact]
    public async Task Roles_are_enforced()
    {
        var admin = await app.Admin();
        var (student, _, _) = await app.Student(admin);
        await student.GetAsync("/api/v1/admin/students").Fails(403);
        await student.PostAsJsonAsync("/api/v1/drives", TestApp.DriveForm()).Fails(403);

        var link = await admin.PostAsJsonAsync("/api/v1/admin/staff", new OfficerForm { FullName = "Officer", Email = "roles-officer@test.edu" }).Read<AccountLinkDto>();
        var officer = await app.Activate(link);
        await officer.Fetch<PagedResult<StudentAccountDto>>("/api/v1/admin/students");
        await officer.GetAsync("/api/v1/admin/staff").Fails(403);
        // An officer must not be able to take over an admin by issuing a password link.
        var adminId = await app.WithDb(db => db.Users.Where(u => u.Email == "admin@test.edu").Select(u => u.Id).SingleAsync());
        await officer.PostAsync($"/api/v1/admin/accounts/{adminId}/link", null).Fails(403);
        await officer.PostAsync($"/api/v1/admin/accounts/{adminId}/deactivate", null).Fails(403);
    }

    [Fact]
    public async Task Deactivated_account_loses_access_immediately()
    {
        var admin = await app.Admin();
        var (student, id, form) = await app.Student(admin);
        await student.Fetch<StudentDashboardDto>("/api/v1/me/dashboard");
        await admin.PostAsync($"/api/v1/admin/accounts/{id}/deactivate", null).Ok();
        await student.GetAsync("/api/v1/me/dashboard").Fails(401);
        await app.CreateClient().PostAsJsonAsync("/api/v1/auth/login", new LoginRequest { Email = form.Email, Password = TestApp.Password }).Fails(403);
    }

    [Fact]
    public async Task Repeated_failures_lock_the_account()
    {
        var (_, _, form) = await app.Student(await app.Admin());
        var client = app.CreateClient();
        for (var i = 0; i < 5; i++) await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest { Email = form.Email, Password = "wrong" }).Fails(401);
        await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest { Email = form.Email, Password = TestApp.Password }).Fails(429);
    }

    [Fact]
    public async Task Refresh_rotates_and_logout_ends_the_session()
    {
        var client = app.CreateClient();
        var first = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest { Email = "admin@test.edu", Password = TestApp.Password }).Read<AuthResponse>();
        var second = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest { RefreshToken = first.RefreshToken }).Read<AuthResponse>();
        Assert.NotEqual(first.RefreshToken, second.RefreshToken);
        await client.PostAsJsonAsync("/api/v1/auth/logout", new RefreshRequest { RefreshToken = second.RefreshToken }).Ok();
        await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest { RefreshToken = second.RefreshToken }).Fails(401);
    }
}
