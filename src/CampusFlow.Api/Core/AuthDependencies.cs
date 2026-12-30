using System.Security.Claims;
using CampusFlow.Api.Data;
using CampusFlow.Shared;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace CampusFlow.Api.Core;

public static class Policies
{
    public const string Student = nameof(Student);
    public const string Staff = nameof(Staff);
    public const string Admin = nameof(Admin);
}

public static class AuthDependencies
{
    public static void AddTokenAuthentication(this IServiceCollection services)
    {
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<SigningKeyService, AppOptions>((o, keys, app) =>
            {
                o.MapInboundClaims = false;
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = app.Issuer,
                    ValidAudience = app.Issuer,
                    ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                    IssuerSigningKeyResolver = (_, _, _, _) => [keys.Key],
                    NameClaimType = "name",
                    RoleClaimType = "role",
                    ClockSkew = TimeSpan.FromSeconds(30)
                };
                o.Events = new JwtBearerEvents
                {
                    // A deactivated account, or one whose role changed, loses access immediately.
                    OnTokenValidated = async ctx =>
                    {
                        var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                        var id = ctx.Principal!.Id();
                        var user = await db.Users.Where(u => u.Id == id).Select(u => new { u.IsActive, u.Role, u.FullName }).FirstOrDefaultAsync();
                        if (user is not { IsActive: true } || !ctx.Principal!.IsInRole(user.Role.ToString())) ctx.Fail("Account is not active.");
                        else db.Actor = new(id, user.FullName, user.Role);
                    }
                };
            });
        services.AddAuthorizationBuilder()
            .AddPolicy(Policies.Student, p => p.RequireRole(nameof(UserRole.Student)))
            .AddPolicy(Policies.Staff, p => p.RequireRole(nameof(UserRole.Officer), nameof(UserRole.Admin)))
            .AddPolicy(Policies.Admin, p => p.RequireRole(nameof(UserRole.Admin)));
    }

    public static int Id(this ClaimsPrincipal user) => int.TryParse(user.FindFirstValue("sub"), out var id) ? id : 0;
    public static bool IsAdmin(this ClaimsPrincipal user) => user.IsInRole(nameof(UserRole.Admin));
}
