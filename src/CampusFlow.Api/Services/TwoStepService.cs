using System.Security.Cryptography;
using System.Text;
using CampusFlow.Api.Core;
using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Services;

/// <summary>Checks two-step codes and recovery codes. Each works once, even if sent twice at the same moment.</summary>
public class TwoStepService(AppDbContext db)
{
    public const int CodeCount = 10;

    public async Task<bool> CheckAsync(User user, string? code)
    {
        if (user.TwoStepSecret is not { } secret || string.IsNullOrWhiteSpace(code)) return false;
        var text = new string(code.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        if (text.Length == 6)
        {
            if (Totp.Match(secret, text, DateTime.UtcNow) is not { } step) return false;
            return await db.Users.Where(u => u.Id == user.Id && u.TwoStepLastStep < step).ExecuteUpdateAsync(s => s.SetProperty(u => u.TwoStepLastStep, step)) == 1;
        }
        var hash = Hash(text);
        return user.TwoStepOn && await db.RecoveryCodes.Where(c => c.UserId == user.Id && c.CodeHash == hash).ExecuteDeleteAsync() == 1;
    }

    public Task<int> CodesLeftAsync(int userId) => db.RecoveryCodes.CountAsync(c => c.UserId == userId);

    /// <summary>Replaces the recovery codes. The caller saves.</summary>
    public async Task<List<string>> NewCodesAsync(User user)
    {
        await db.RecoveryCodes.Where(c => c.UserId == user.Id).ExecuteDeleteAsync();
        // No 0, O, 1 or I, which are easily misread on paper.
        var codes = Enumerable.Range(0, CodeCount).Select(_ => RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZ23456789", 10)).ToList();
        db.RecoveryCodes.AddRange(codes.Select(c => new RecoveryCode { UserId = user.Id, CodeHash = Hash(c) }));
        return codes.Select(c => $"{c[..5]}-{c[5..]}").ToList();
    }

    public async Task TurnOffAsync(User user)
    {
        (user.TwoStepOn, user.TwoStepSecret) = (false, null);
        await db.RecoveryCodes.Where(c => c.UserId == user.Id).ExecuteDeleteAsync();
    }

    private static string Hash(string code) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code)));
}
