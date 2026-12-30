using System.Security.Cryptography;
using System.Text;
using CampusFlow.Api.Core;
using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Api.Repositories;
using CampusFlow.Shared;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace CampusFlow.Api.Services;

public class AuthService(AppDbContext db, UserRepository users, SigningKeyService keys, AppOptions options, NotificationService notifications)
{
    private static readonly TimeSpan AccessLifetime = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan RefreshLifetime = TimeSpan.FromDays(14);
    // Two tabs may refresh at the same moment; the loser is still accepted for this long.
    private static readonly TimeSpan RefreshGrace = TimeSpan.FromSeconds(60);
    private const int MaxFailures = 5;
    private static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(10);

    private static readonly PasswordHasher<User> Hasher = new();
    private static readonly string DummyHash = Hasher.HashPassword(new User(), Guid.NewGuid().ToString());

    public static string HashPassword(string password) => Hasher.HashPassword(new User(), password);

    public async Task<AuthResponse> LoginAsync(LoginRequest req)
    {
        var user = await users.FindByEmailAsync(req.Email);
        var now = DateTime.UtcNow;
        if (user?.LockedUntil > now) throw new ApiException(429, "Too many failed attempts. Try again in a few minutes.");

        // Hash even when the account is unknown, so response time does not reveal which emails exist.
        var firstPassword = user is { IsActive: true, PasswordHash: null } && IsFirstPassword(user, req.Password);
        var ok = Hasher.VerifyHashedPassword(new User(), user?.PasswordHash ?? DummyHash, req.Password) != PasswordVerificationResult.Failed;
        if (firstPassword) return await StartFirstSignInAsync(user!);
        if (user?.PasswordHash == null || !ok)
        {
            if (user != null)
            {
                user.FailedLogins++;
                if (user.FailedLogins >= MaxFailures) (user.FailedLogins, user.LockedUntil) = (0, now + LockDuration);
                await db.SaveChangesAsync();
            }
            throw new ApiException(401, "Email or password is incorrect. If your account is new, use the activation link first.");
        }
        if (!user.IsActive) throw ApiException.Forbidden("This account has been deactivated. Contact the placement office.");

        (user.FailedLogins, user.LockedUntil, user.LastLoginAt) = (0, null, now);
        return await IssueAsync(user);
    }

    /// <summary>
    /// A student who has never signed in can use the part of their email before the @, which for college emails is the roll number.
    /// Classmates can guess it, so it opens nothing except the page where the student chooses their own password, and stops working after that.
    /// </summary>
    private static bool IsFirstPassword(User user, string password) =>
        user.Role == UserRole.Student && string.Equals(user.Email.Split('@')[0], password.Trim(), StringComparison.OrdinalIgnoreCase);

    private async Task<AuthResponse> StartFirstSignInAsync(User user)
    {
        var token = NewToken();
        await db.UserTokens.Where(t => t.UserId == user.Id && t.UsedAt == null).ExecuteDeleteAsync();
        db.UserTokens.Add(new UserToken { UserId = user.Id, TokenHash = Hash(token), ExpiresAt = DateTime.UtcNow.AddMinutes(30) });
        await db.SaveChangesAsync();
        return new("", DateTime.UtcNow, "", new(user.Id, user.Email, user.FullName, user.Role), token);
    }

    private static void RequireOwnPassword(User user, string password)
    {
        if (IsFirstPassword(user, password)) throw ApiException.BadRequest("Choose a password other than your roll number, which classmates can guess.");
    }

    public async Task<AuthResponse> RefreshAsync(string refreshToken)
    {
        var hash = Hash(refreshToken);
        var now = DateTime.UtcNow;
        var row = await db.RefreshTokens.Include(t => t.User).FirstOrDefaultAsync(t => t.TokenHash == hash);
        if (row == null || row.ExpiresAt < now || !row.User.IsActive || (row.RevokedAt != null && row.RevokedAt < now - RefreshGrace))
            throw new ApiException(401, "Your session has expired. Sign in again.");
        row.RevokedAt ??= now;
        return await IssueAsync(row.User);
    }

    /// <summary>Signing out deletes the token, so the refresh grace period does not apply to it.</summary>
    public Task LogoutAsync(string refreshToken)
    {
        var hash = Hash(refreshToken);
        return db.RefreshTokens.Where(t => t.TokenHash == hash).ExecuteDeleteAsync();
    }

    public async Task<TokenInfoDto> InspectLinkAsync(string token)
    {
        var row = await FindLinkAsync(token);
        return new(row.User.FullName, row.User.Email, row.User.ActivatedAt == null);
    }

    /// <summary>Completes both account activation and password reset, then signs the user in.</summary>
    public async Task<AuthResponse> SetPasswordAsync(SetPasswordRequest req)
    {
        var row = await FindLinkAsync(req.Token);
        RequireOwnPassword(row.User, req.Password);
        var now = DateTime.UtcNow;
        var claimed = await db.UserTokens.Where(t => t.Id == row.Id && t.UsedAt == null).ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now));
        if (claimed == 0) throw ApiException.BadRequest("This link has already been used.");
        var user = row.User;
        user.PasswordHash = HashPassword(req.Password);
        user.ActivatedAt ??= now;
        (user.FailedLogins, user.LockedUntil, user.LastLoginAt) = (0, null, now);
        await db.RefreshTokens.Where(t => t.UserId == user.Id).ExecuteDeleteAsync();
        return await IssueAsync(user);
    }

    public async Task ForgotPasswordAsync(string email)
    {
        var user = await users.FindByEmailAsync(email);
        if (user is { IsActive: true } && options.EmailConfigured) await SendLinkAsync(user);
    }

    /// <summary>Creates a fresh activation or reset link and emails it when email is configured.</summary>
    public async Task<AccountLinkDto> SendLinkAsync(User user)
    {
        var activation = user.ActivatedAt == null;
        var token = NewToken();
        var expires = DateTime.UtcNow + (activation ? ActivationLife : TimeSpan.FromHours(2));
        await db.UserTokens.Where(t => t.UserId == user.Id && t.UsedAt == null).ExecuteDeleteAsync();
        db.UserTokens.Add(new UserToken { UserId = user.Id, TokenHash = Hash(token), ExpiresAt = expires });
        await db.SaveChangesAsync();
        var link = $"{options.FrontendUrl}/set-password?token={token}";
        var queued = activation
            ? await notifications.EmailAsync(user, ActivationSubject, ActivationBody(user), link)
            : await notifications.EmailAsync(user, "Reset your CampusFlow password", $"Hello {user.FullName},\nOpen the link below to choose a new password. It works once and expires in 2 hours. If you did not ask for this, ignore this email.", link);
        return new(link, expires, queued);
    }

    private const string ActivationSubject = "Activate your CampusFlow account";
    private static readonly TimeSpan ActivationLife = TimeSpan.FromDays(7);
    private static string ActivationBody(User user) => $"Hello {user.FullName},\nYour placement account is ready. Open the link below to choose a password. It works once and expires in 7 days.";

    /// <summary>Activation emails for newly imported accounts, saved together because there can be thousands. Without email, staff copy links one at a time instead.</summary>
    public async Task EmailActivationLinksAsync(List<User> created)
    {
        if (!options.EmailConfigured || created.Count == 0) return;
        var mail = new List<(User, string, string, string)>();
        foreach (var user in created)
        {
            var token = NewToken();
            db.UserTokens.Add(new UserToken { UserId = user.Id, TokenHash = Hash(token), ExpiresAt = DateTime.UtcNow + ActivationLife });
            mail.Add((user, ActivationSubject, ActivationBody(user), $"{options.FrontendUrl}/set-password?token={token}"));
        }
        await notifications.EmailManyAsync(mail);
    }

    public async Task<AuthResponse> ChangePasswordAsync(int userId, ChangePasswordRequest req)
    {
        var user = await users.FindAsync(userId) ?? throw ApiException.NotFound("Account");
        if (Hasher.VerifyHashedPassword(user, user.PasswordHash ?? DummyHash, req.CurrentPassword) == PasswordVerificationResult.Failed)
            throw ApiException.BadRequest("Your current password is incorrect.");
        RequireOwnPassword(user, req.NewPassword);
        user.PasswordHash = HashPassword(req.NewPassword);
        await db.RefreshTokens.Where(t => t.UserId == userId).ExecuteDeleteAsync();
        return await IssueAsync(user);
    }

    private async Task<UserToken> FindLinkAsync(string token)
    {
        var hash = Hash(token);
        var row = await db.UserTokens.Include(t => t.User).FirstOrDefaultAsync(t => t.TokenHash == hash);
        if (row == null || row.UsedAt != null || row.ExpiresAt < DateTime.UtcNow || !row.User.IsActive)
            throw ApiException.BadRequest("This link is invalid or has expired. Ask for a new one.");
        return row;
    }

    private async Task<AuthResponse> IssueAsync(User user)
    {
        var now = DateTime.UtcNow;
        var expires = now + AccessLifetime;
        var access = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = options.Issuer,
            Audience = options.Issuer,
            IssuedAt = now,
            NotBefore = now,
            Expires = expires,
            Claims = new Dictionary<string, object> { ["sub"] = user.Id.ToString(), ["name"] = user.FullName, ["email"] = user.Email, ["role"] = user.Role.ToString() },
            SigningCredentials = new SigningCredentials(keys.Key, SecurityAlgorithms.RsaSha256)
        });
        var refresh = NewToken();
        db.RefreshTokens.Add(new RefreshToken { UserId = user.Id, TokenHash = Hash(refresh), ExpiresAt = now + RefreshLifetime });
        await db.SaveChangesAsync();
        return new(access, expires, refresh, new UserDto(user.Id, user.Email, user.FullName, user.Role));
    }

    private static string NewToken() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
