using CampusFlow.Api.Core;
using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Api.Repositories;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Services;

/// <summary>Delivers queued email and push messages, retrying with growing delays.</summary>
public class DeliveryWorker(IServiceScopeFactory scopes, OutboxSignal signal, SiteUse use, ILogger<DeliveryWorker> log) : BackgroundService
{
    private const int MaxAttempts = 5;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var (lastRun, woken) = (DateTime.MinValue, true);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (woken || use.ShouldRun(lastRun, DateTime.UtcNow))
                {
                    lastRun = DateTime.UtcNow;
                    while (await DeliverBatchAsync(ct) > 0) { }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Delivery pass failed"); }
            try { woken = await signal.WaitAsync(TimeSpan.FromMinutes(1), ct); } catch (OperationCanceledException) { return; }
        }
    }

    private async Task<int> DeliverBatchAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var email = scope.ServiceProvider.GetRequiredService<EmailSender>();
        var push = scope.ServiceProvider.GetRequiredService<PushService>();
        var now = DateTime.UtcNow;
        var batch = await db.Outbox.Where(o => o.Status == OutboxStatus.Pending && o.NextAttemptAt <= now).OrderBy(o => o.Id).Take(25).ToListAsync(ct);
        foreach (var m in batch)
        {
            try
            {
                if (m.Channel == OutboxChannel.Email) await email.SendAsync(m.ToEmail!, m.Title, m.Body, m.Link, ct);
                else await push.SendAsync(db, m.UserId, m.Title, m.Body, m.Link, ct);
                (m.Status, m.SentAt, m.Error) = (OutboxStatus.Sent, DateTime.UtcNow, null);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                m.Attempts++;
                m.Error = ex.Message.Length > 300 ? ex.Message[..300] : ex.Message;
                m.NextAttemptAt = DateTime.UtcNow.AddMinutes(Math.Pow(2, m.Attempts));
                if (m.Attempts >= MaxAttempts) m.Status = OutboxStatus.Failed;
                log.LogWarning("{Channel} delivery failed (attempt {Attempt}): {Error}", m.Channel, m.Attempts, m.Error);
            }
            // Account links must not linger once the message is finished with.
            if (m.Status != OutboxStatus.Pending) (m.Body, m.Link) = ("", null);
            await db.SaveChangesAsync(ct);
        }
        return batch.Count;
    }
}

/// <summary>Closes drives at their deadline, sends last-day, interview and offer reminders and submits timed-out attempts.</summary>
public class HousekeepingWorker(IServiceScopeFactory scopes, AppOptions options, SiteUse use, ILogger<HousekeepingWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var lastRun = DateTime.MinValue;
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        do
        {
            try
            {
                if (use.ShouldRun(lastRun, DateTime.UtcNow))
                {
                    lastRun = DateTime.UtcNow;
                    await using var scope = scopes.CreateAsyncScope();
                    await RunAsync(scope.ServiceProvider, options);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Housekeeping failed"); }
            try { if (!await timer.WaitForNextTickAsync(ct)) return; } catch (OperationCanceledException) { return; }
        } while (true);
    }

    public static async Task RunAsync(IServiceProvider sp, AppOptions options)
    {
        var db = sp.GetRequiredService<AppDbContext>();
        var repo = sp.GetRequiredService<DriveRepository>();
        var drives = sp.GetRequiredService<PlacementDriveService>();
        var notifications = sp.GetRequiredService<NotificationService>();
        var now = DateTime.UtcNow;

        foreach (var d in await repo.OpenPastDeadlineAsync(now)) d.Status = DriveStatus.Closed;
        await db.SaveChangesAsync();

        foreach (var d in await repo.DueForReminderAsync(now, now.AddHours(24)))
        {
            d.AutoReminderSent = true;
            await db.SaveChangesAsync();
            // A drive published less than a day before its deadline was announced moments ago.
            if (d.PublishedAt > now.AddHours(-6)) continue;
            var waiting = (await drives.AssuranceAsync(d.Id)).Waiting;
            await notifications.NotifyAsync(waiting.Select(w => w.StudentId), $"Closing soon: {d.DisplayName}",
                $"Registration closes {options.FormatLocal(d.RegistrationDeadline)} and you have not responded yet.", NotificationType.Drive, $"/drives/{d.Id}");
        }

        await sp.GetRequiredService<SchedulingService>().RemindDueAsync();
        await sp.GetRequiredService<OfferService>().RemindDueAsync();
        await sp.GetRequiredService<AssessmentService>().FinishExpiredAsync();
        await db.RefreshTokens.Where(t => t.ExpiresAt < now || t.RevokedAt < now.AddDays(-1)).ExecuteDeleteAsync();
        await db.Outbox.Where(o => o.Status != OutboxStatus.Pending && o.NextAttemptAt < now.AddDays(-30)).ExecuteDeleteAsync();
    }
}
