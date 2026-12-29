using System.ComponentModel.DataAnnotations;

namespace CampusFlow.Shared;

public class DriveForm
{
    [Required(ErrorMessage = "Company name is required"), StringLength(150)]
    public string CompanyName { get; set; } = "";
    [StringLength(300), Url(ErrorMessage = "Enter a full URL, starting with https://")]
    public string? CompanyWebsite { get; set; }
    [Required(ErrorMessage = "Role title is required"), StringLength(150)]
    public string RoleTitle { get; set; } = "";
    public JobType JobType { get; set; } = JobType.FullTime;
    [StringLength(150)] public string? Location { get; set; }
    [Required(ErrorMessage = "Describe the role"), StringLength(8000)]
    public string Description { get; set; } = "";
    [Range(0, 1000, ErrorMessage = "Enter the package in lakhs per annum")]
    public double? PackageLpa { get; set; }
    [Range(0, 10_000_000)] public double? StipendMonthly { get; set; }

    [Range(0, 10, ErrorMessage = "CGPA is out of 10")] public double MinCgpa { get; set; }
    [Range(0, 100)] public double MinTenthPercent { get; set; }
    [Range(0, 100)] public double MinTwelfthPercent { get; set; }
    [Range(0, 50)] public int MaxActiveBacklogs { get; set; }
    /// <summary>Empty means every department is eligible.</summary>
    public List<string> Departments { get; set; } = [];
    /// <summary>Empty means every graduation year is eligible.</summary>
    public List<int> GraduationYears { get; set; } = [];
    public bool AllowPlacedStudents { get; set; }

    [Required(ErrorMessage = "Set a registration deadline")]
    public DateTime? RegistrationDeadline { get; set; }
    public DateTime? DriveDate { get; set; }
    public List<StageForm> Stages { get; set; } = [];
}

public class StageForm
{
    public int? Id { get; set; }
    [Required(ErrorMessage = "Name every stage"), StringLength(100)]
    public string Name { get; set; } = "";
    public DateTime? ScheduledAt { get; set; }
    [StringLength(1000)] public string? Instructions { get; set; }
}

public record StageDto(int Id, int Order, string Name, DateTime? ScheduledAt, string? Instructions);

public record EligibilityCheck(string Label, string Required, string Actual, bool Passed);

public record EligibilityResult(bool Eligible, List<EligibilityCheck> Checks);

public record DriveSummaryDto(
    int Id, string CompanyName, string RoleTitle, JobType JobType, string? Location,
    double? PackageLpa, double? StipendMonthly, DateTime RegistrationDeadline, DateTime? DriveDate,
    DriveStatus Status, bool AcceptingRegistrations,
    bool? Eligible, RegistrationStatus? MyStatus, bool Declined, int RegistrationCount);

public record DriveDetailDto(
    int Id, DriveStatus Status, bool AcceptingRegistrations, DriveForm Drive, List<StageDto> Stages,
    DateTime CreatedAt, DateTime? PublishedAt, int RegistrationCount,
    EligibilityResult? Eligibility, MyRegistrationDto? MyRegistration, bool Declined);

public record StageEventDto(string StageName, StageOutcome Outcome, string? Note, DateTime At);

public record MyRegistrationDto(
    int Id, RegistrationStatus Status, int? CurrentStageId, StageOutcome? CurrentOutcome,
    DateTime RegisteredAt, List<StageEventDto> History, OfferStatus? Offer)
{
    /// <summary>Selected, and has neither declined the offer nor had it withdrawn.</summary>
    public bool HoldsOffer => Status == RegistrationStatus.Selected && Offer is null or OfferStatus.Offered or OfferStatus.Accepted;
}

public record MyApplicationDto(
    int DriveId, string CompanyName, string RoleTitle, double? PackageLpa, DriveStatus DriveStatus,
    List<StageDto> Stages, MyRegistrationDto Registration);

public class DeclineRequest
{
    [StringLength(300)] public string? Reason { get; set; }
}

public class DriveStatusRequest { public DriveStatus Status { get; set; } }

public record CandidateDto(
    int RegistrationId, int StudentId, string FullName, string Email, string RollNumber, string Department,
    int GraduationYear, double Cgpa, string? ResumeUrl, RegistrationStatus Status, int? CurrentStageId,
    string? CurrentStageName, StageOutcome? CurrentOutcome, DateTime RegisteredAt, bool HasResumeFile);

public class StageUpdateRequest
{
    [MinLength(1, ErrorMessage = "Select at least one candidate")] public List<int> RegistrationIds { get; set; } = [];
    public int StageId { get; set; }
    public StageOutcome Outcome { get; set; }
    [StringLength(500)] public string? Note { get; set; }
    public bool Notify { get; set; } = true;
}

public record AssuranceStudentDto(int StudentId, string FullName, string RollNumber, string Department, bool Seen, string? DeclineReason);

/// <summary>Shows whether every eligible student has seen and answered an opportunity.</summary>
public record AssuranceDto(
    int Eligible, int Seen, int Registered, int Declined, int NoResponse, DateTime? LastReminderAt,
    List<AssuranceStudentDto> Waiting, List<AssuranceStudentDto> DeclinedStudents);

public record ImportRowDto(int Row, string Key, string? Name, string Summary, bool Ok, string? Error);

public record ImportResultDto(bool Committed, int Total, int Valid, int Failed, int Created, int Updated, int Unchanged, List<ImportRowDto> Rows);
