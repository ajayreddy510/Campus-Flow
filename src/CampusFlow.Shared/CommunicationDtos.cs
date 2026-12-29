using System.ComponentModel.DataAnnotations;

namespace CampusFlow.Shared;

public record NotificationDto(int Id, string Title, string Body, NotificationType Type, string? Link, DateTime CreatedAt, bool Read);

public record NotificationListDto(int Unread, List<NotificationDto> Items);

public class BroadcastForm
{
    [Required(ErrorMessage = "Write a subject"), StringLength(150)] public string Subject { get; set; } = "";
    [Required(ErrorMessage = "Write a message"), StringLength(5000)] public string Message { get; set; } = "";
    public BroadcastAudience Audience { get; set; }
    public int? DriveId { get; set; }
    public RegistrationStatus? RegistrationStatus { get; set; }
    public List<string> Departments { get; set; } = [];
    public List<int> GraduationYears { get; set; } = [];
    public bool SendEmail { get; set; } = true;
    public bool SendPush { get; set; } = true;
}

public record BroadcastDto(int Id, string Subject, string Message, string AudienceLabel, int Recipients, bool Email, bool Push, string SentBy, DateTime SentAt);

public record CountDto(int Count);

public record DeliveryStatusDto(bool EmailConfigured, bool PushConfigured, int Pending, int Sent, int Failed, List<string> RecentErrors);

public record PushKeyDto(string PublicKey);

public class PushSubscriptionRequest
{
    [Required, StringLength(1000)] public string Endpoint { get; set; } = "";
    [Required, StringLength(200)] public string P256dh { get; set; } = "";
    [Required, StringLength(100)] public string Auth { get; set; } = "";
}

public class AudienceRequest
{
    public BroadcastAudience Audience { get; set; }
    public int? DriveId { get; set; }
    public RegistrationStatus? RegistrationStatus { get; set; }
    public List<string> Departments { get; set; } = [];
    public List<int> GraduationYears { get; set; } = [];

    public static AudienceRequest From(BroadcastForm f) =>
        new() { Audience = f.Audience, DriveId = f.DriveId, RegistrationStatus = f.RegistrationStatus, Departments = f.Departments, GraduationYears = f.GraduationYears };
    public BroadcastForm ToForm() =>
        new() { Audience = Audience, DriveId = DriveId, RegistrationStatus = RegistrationStatus, Departments = Departments, GraduationYears = GraduationYears };
}
