using System.Linq.Expressions;
using CampusFlow.Shared;

namespace CampusFlow.Api.Models;

public class PlacementDrive
{
    public int Id { get; set; }
    public string CompanyName { get; set; } = "";
    public string? CompanyWebsite { get; set; }
    public string RoleTitle { get; set; } = "";
    public JobType JobType { get; set; }
    public string? Location { get; set; }
    public string Description { get; set; } = "";
    public double? PackageLpa { get; set; }
    public double? StipendMonthly { get; set; }
    public double MinCgpa { get; set; }
    public double MinTenthPercent { get; set; }
    public double MinTwelfthPercent { get; set; }
    public int MaxActiveBacklogs { get; set; }
    public List<string> Departments { get; set; } = [];
    public List<int> GraduationYears { get; set; } = [];
    public bool AllowPlacedStudents { get; set; }
    public DateTime RegistrationDeadline { get; set; }
    public DateTime? DriveDate { get; set; }
    public DriveStatus Status { get; set; }
    public int CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? PublishedAt { get; set; }
    public DateTime? LastReminderAt { get; set; }
    /// <summary>Set once the automatic 24-hour reminder has gone out for the current deadline.</summary>
    public bool AutoReminderSent { get; set; }
    public List<DriveStage> Stages { get; set; } = [];
    public List<DriveRegistration> Registrations { get; set; } = [];

    public bool IsAccepting(DateTime now) => Status == DriveStatus.Open && RegistrationDeadline > now;
    public string DisplayName => $"{CompanyName} – {RoleTitle}";
}

public class DriveStage
{
    public int Id { get; set; }
    public int DriveId { get; set; }
    public int Order { get; set; }
    public string Name { get; set; } = "";
    public DateTime? ScheduledAt { get; set; }
    public string? Instructions { get; set; }
}

public class DriveRegistration
{
    public int Id { get; set; }
    public int DriveId { get; set; }
    public PlacementDrive Drive { get; set; } = null!;
    public int StudentId { get; set; }
    public StudentProfile Student { get; set; } = null!;
    public RegistrationStatus Status { get; set; }
    public int? CurrentStageId { get; set; }
    public DriveStage? CurrentStage { get; set; }
    public StageOutcome? CurrentOutcome { get; set; }
    public DateTime RegisteredAt { get; set; } = DateTime.UtcNow;
    public List<StageEvent> History { get; set; } = [];
    public Offer? Offer { get; set; }

    /// <summary>
    /// The one rule for who counts as placed: selected, and has neither declined the offer nor had it withdrawn.
    /// Selected candidates count before an offer is made, so colleges that do not use offers still get figures.
    /// </summary>
    public static readonly Expression<Func<DriveRegistration, bool>> HoldsOffer = r =>
        r.Status == RegistrationStatus.Selected && (r.Offer == null || r.Offer.Status == OfferStatus.Offered || r.Offer.Status == OfferStatus.Accepted);
}

public class StageEvent
{
    public int Id { get; set; }
    public int RegistrationId { get; set; }
    public string StageName { get; set; } = "";
    public StageOutcome Outcome { get; set; }
    public string? Note { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    public int RecordedById { get; set; }
}

/// <summary>Records that a student saw a drive, and whether they chose to skip it.</summary>
public class DriveResponse
{
    public int DriveId { get; set; }
    public int StudentId { get; set; }
    public DateTime ViewedAt { get; set; } = DateTime.UtcNow;
    public DateTime? DeclinedAt { get; set; }
    public string? DeclineReason { get; set; }
}

/// <summary>An offer a student holds, with its yearly package when there is one.</summary>
public readonly record struct HeldOffer(int DriveId, double? Lpa);
