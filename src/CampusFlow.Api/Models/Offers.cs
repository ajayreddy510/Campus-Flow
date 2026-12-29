using CampusFlow.Shared;

namespace CampusFlow.Api.Models;

public class Offer
{
    public int RegistrationId { get; set; }
    public DriveRegistration Registration { get; set; } = null!;
    public OfferStatus Status { get; set; }
    public double? PackageLpa { get; set; }
    public double? StipendMonthly { get; set; }
    public string? Location { get; set; }
    public DateOnly? JoiningDate { get; set; }
    public DateTime RespondBy { get; set; }
    public string? Note { get; set; }
    public DateTime IssuedAt { get; set; } = DateTime.UtcNow;
    public DateTime? RespondedAt { get; set; }
    public string? DeclineReason { get; set; }
    public string? LetterName { get; set; }
    public bool ReminderSent { get; set; }
    /// <summary>Goes up with every change, and stops an edit and a reply from overwriting each other.</summary>
    public int Version { get; set; }

    public bool IsLive => Status is OfferStatus.Offered or OfferStatus.Accepted;
}

public class OfferLetter
{
    public int RegistrationId { get; set; }
    public byte[] Content { get; set; } = [];
}
