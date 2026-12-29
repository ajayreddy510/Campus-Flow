using CampusFlow.Shared;

namespace CampusFlow.Api.Models;

public class Notification
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public NotificationType Type { get; set; }
    public string? Link { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReadAt { get; set; }
}

public class Broadcast
{
    public int Id { get; set; }
    public string Subject { get; set; } = "";
    public string Message { get; set; } = "";
    public string AudienceLabel { get; set; } = "";
    public int Recipients { get; set; }
    public bool Email { get; set; }
    public bool Push { get; set; }
    public int SentById { get; set; }
    public User SentBy { get; set; } = null!;
    public DateTime SentAt { get; set; } = DateTime.UtcNow;
}

public class PushSubscriptionRecord
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string Endpoint { get; set; } = "";
    public string P256dh { get; set; } = "";
    public string Auth { get; set; } = "";
}

public enum OutboxChannel { Email, Push }
public enum OutboxStatus { Pending, Sent, Failed }

/// <summary>Email or push waiting to be delivered. Stored so nothing is lost on a restart.</summary>
public class OutboxMessage
{
    public int Id { get; set; }
    public OutboxChannel Channel { get; set; }
    public int UserId { get; set; }
    public string? ToEmail { get; set; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string? Link { get; set; }
    public OutboxStatus Status { get; set; }
    public int Attempts { get; set; }
    public DateTime NextAttemptAt { get; set; } = DateTime.UtcNow;
    public DateTime? SentAt { get; set; }
    public string? Error { get; set; }
}
