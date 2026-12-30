using CampusFlow.Api.Core;
using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Services;

/// <summary>Wakes the delivery worker as soon as something is queued.</summary>
public class OutboxSignal
{
    private readonly SemaphoreSlim _gate = new(0, 1);
    public void Wake() { try { _gate.Release(); } catch (SemaphoreFullException) { } }
    /// <summary>True when woken by a new message, false when the time ran out.</summary>
    public Task<bool> WaitAsync(TimeSpan timeout, CancellationToken ct) => _gate.WaitAsync(timeout, ct);
}

public class NotificationService(AppDbContext db, AppOptions options, OutboxSignal signal)
{
    /// <summary>Stores an in-app notification for each user and queues email and push where asked for.</summary>
    public async Task NotifyAsync(IEnumerable<int> userIds, string title, string body, NotificationType type, string? path, bool email = true, bool push = true)
    {
        var ids = userIds.Distinct().ToList();
        if (ids.Count == 0) return;
        var users = await db.Users.Where(u => ids.Contains(u.Id) && u.IsActive).Select(u => new { u.Id, u.Email }).ToListAsync();
        var pushUsers = push ? (await db.PushSubscriptions.Where(p => ids.Contains(p.UserId)).Select(p => p.UserId).Distinct().ToListAsync()).ToHashSet() : [];
        var link = path == null ? null : options.FrontendUrl + path;
        foreach (var u in users)
        {
            db.Notifications.Add(new Notification { UserId = u.Id, Title = title, Body = body, Type = type, Link = path });
            if (email && options.EmailConfigured)
                db.Outbox.Add(new OutboxMessage { Channel = OutboxChannel.Email, UserId = u.Id, ToEmail = u.Email, Title = title, Body = body, Link = link });
            if (pushUsers.Contains(u.Id))
                db.Outbox.Add(new OutboxMessage { Channel = OutboxChannel.Push, UserId = u.Id, Title = title, Body = body, Link = path });
        }
        await db.SaveChangesAsync();
        signal.Wake();
    }

    /// <summary>Queues an email only, for account links that should not appear in the app.</summary>
    public async Task<bool> EmailAsync(User user, string subject, string body, string link)
    {
        if (!options.EmailConfigured) return false;
        await EmailManyAsync([(user, subject, body, link)]);
        return true;
    }

    public async Task EmailManyAsync(List<(User User, string Subject, string Body, string Link)> mail)
    {
        db.Outbox.AddRange(mail.Select(m => new OutboxMessage { Channel = OutboxChannel.Email, UserId = m.User.Id, ToEmail = m.User.Email, Title = m.Subject, Body = m.Body, Link = m.Link }));
        await db.SaveChangesAsync();
        signal.Wake();
    }

    public async Task<NotificationListDto> ListAsync(int userId, int take)
    {
        var items = await db.Notifications.Where(n => n.UserId == userId).OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id)
            .Take(Math.Clamp(take, 1, 100)).AsNoTracking().ToListAsync();
        var unread = await db.Notifications.CountAsync(n => n.UserId == userId && n.ReadAt == null);
        return new(unread, items.Select(n => new NotificationDto(n.Id, n.Title, n.Body, n.Type, n.Link, n.CreatedAt, n.ReadAt != null)).ToList());
    }

    public Task MarkReadAsync(int userId, int? id)
    {
        var now = DateTime.UtcNow;
        return db.Notifications.Where(n => n.UserId == userId && n.ReadAt == null && (id == null || n.Id == id))
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, now));
    }

    public async Task SubscribeAsync(int userId, PushSubscriptionRequest req)
    {
        if (!PushService.IsTrustedEndpoint(req.Endpoint)) throw ApiException.BadRequest("This browser's push service is not supported.");
        var row = await db.PushSubscriptions.FirstOrDefaultAsync(p => p.Endpoint == req.Endpoint);
        if (row == null) db.PushSubscriptions.Add(row = new PushSubscriptionRecord { Endpoint = req.Endpoint });
        (row.UserId, row.P256dh, row.Auth) = (userId, req.P256dh, req.Auth);
        await db.SaveChangesAsync();
    }

    public Task UnsubscribeAsync(int userId, string endpoint) =>
        db.PushSubscriptions.Where(p => p.UserId == userId && p.Endpoint == endpoint).ExecuteDeleteAsync();

    public async Task<DeliveryStatusDto> DeliveryStatusAsync()
    {
        var counts = await db.Outbox.GroupBy(o => o.Status).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
        var errors = await db.Outbox.Where(o => o.Error != null && o.Status != OutboxStatus.Sent).OrderByDescending(o => o.Id).Select(o => o.Error!).Take(3).ToListAsync();
        return new(options.EmailConfigured, true, counts.GetValueOrDefault(OutboxStatus.Pending), counts.GetValueOrDefault(OutboxStatus.Sent), counts.GetValueOrDefault(OutboxStatus.Failed), errors);
    }
}
