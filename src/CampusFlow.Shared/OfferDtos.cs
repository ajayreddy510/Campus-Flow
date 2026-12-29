using System.ComponentModel.DataAnnotations;

namespace CampusFlow.Shared;

public class OfferForm
{
    [Range(0, 1000, ErrorMessage = "Enter the package in lakhs per annum")] public double? PackageLpa { get; set; }
    [Range(0, 10_000_000, ErrorMessage = "Enter the monthly stipend in rupees")] public double? StipendMonthly { get; set; }
    [StringLength(150)] public string? Location { get; set; }
    public DateOnly? JoiningDate { get; set; }
    [Required(ErrorMessage = "Set a date to reply by")] public DateTime? RespondBy { get; set; }
    [StringLength(2000)] public string? Note { get; set; }
}

public class IssueOffersRequest
{
    [MinLength(1, ErrorMessage = "Select at least one candidate")] public List<int> RegistrationIds { get; set; } = [];
    [Required] public OfferForm Offer { get; set; } = new();
}

/// <summary>Version is the one the student was looking at, so nobody accepts terms they have not seen.</summary>
public class OfferReply
{
    public bool Accept { get; set; }
    public int Version { get; set; }
    [StringLength(500)] public string? Reason { get; set; }
}

public record OfferDto(OfferStatus Status, OfferForm Terms, DateTime IssuedAt, DateTime? RespondedAt, string? DeclineReason, string? LetterName, int Version);

/// <summary>A selected candidate, with their offer once there is one.</summary>
public record OfferCandidateDto(int RegistrationId, string FullName, string RollNumber, string Department, bool Selected, OfferDto? Offer);

public record MyOfferDto(int RegistrationId, int DriveId, string CompanyName, string RoleTitle, OfferDto Offer);

public record OfferToAnswerDto(int DriveId, string CompanyName, DateTime RespondBy);
