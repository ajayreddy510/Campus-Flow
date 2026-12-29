using System.Net;
using System.Text.Json;
using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using Microsoft.EntityFrameworkCore;
using WebPush;

namespace CampusFlow.Api.Core;

/// <summary>Browser push through the Web Push standard. VAPID keys are generated once and stored.</summary>
public class PushService(AppOptions options)
{
    // The server posts to the stored endpoint, so only real browser push services are accepted.
    private static readonly string[] TrustedHosts =
        ["fcm.googleapis.com", ".push.services.mozilla.com", ".notify.windows.com", ".push.apple.com"];

    private VapidDetails? _vapid;

    public string PublicKey => _vapid?.PublicKey ?? "";

    public async Task LoadAsync(AppDbContext db)
    {
        const string name = "vapid-keys";
        var row = await db.Secrets.FirstOrDefaultAsync(s => s.Name == name);
        if (row == null)
        {
            var keys = VapidHelper.GenerateVapidKeys();
            row = new AppSecret { Name = name, Value = $"{keys.PublicKey}|{keys.PrivateKey}" };
            db.Secrets.Add(row);
            await db.SaveChangesAsync();
        }
        var parts = row.Value.Split('|');
        var subject = options.EmailFrom != null ? $"mailto:{options.EmailFrom}" : "mailto:placements@example.com";
        _vapid = new VapidDetails(subject, parts[0], parts[1]);
    }

    public static bool IsTrustedEndpoint(string endpoint) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.IsDefaultPort &&
        TrustedHosts.Any(h => h[0] == '.' ? uri.Host.EndsWith(h) : uri.Host == h);

    /// <summary>Sends to every browser the user has subscribed and drops subscriptions that no longer exist.</summary>
    public async Task SendAsync(AppDbContext db, int userId, string title, string body, string? link, CancellationToken ct)
    {
        var subs = await db.PushSubscriptions.Where(s => s.UserId == userId).ToListAsync(ct);
        if (subs.Count == 0) return;
        var payload = JsonSerializer.Serialize(new { title, body = body.Length > 300 ? body[..300] + "…" : body, link });
        using var client = new WebPushClient();
        Exception? failure = null;
        var delivered = 0;
        foreach (var s in subs)
        {
            try
            {
                await client.SendNotificationAsync(new PushSubscription(s.Endpoint, s.P256dh, s.Auth), payload, _vapid, ct);
                delivered++;
            }
            catch (WebPushException ex) when (ex.StatusCode is HttpStatusCode.Gone or HttpStatusCode.NotFound)
            {
                db.PushSubscriptions.Remove(s);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { failure = ex; }
        }
        // Retrying after a partial success would notify the same person twice.
        if (failure != null && delivered == 0) throw failure;
    }
}
