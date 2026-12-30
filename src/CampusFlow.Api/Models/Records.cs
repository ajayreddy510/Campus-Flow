using CampusFlow.Shared;

namespace CampusFlow.Api.Models;

/// <summary>Marks a student sent for checking. One per student; sending again replaces it.</summary>
public class MarksRequest
{
    public int StudentId { get; set; }
    public StudentProfile Student { get; set; } = null!;
    public double Cgpa { get; set; }
    public double TenthPercent { get; set; }
    public double TwelfthPercent { get; set; }
    public int ActiveBacklogs { get; set; }
    public MarksStatus Status { get; set; }
    public DateTime SubmittedAt { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? Reason { get; set; }
    public int Version { get; set; }
}

/// <summary>The marksheet behind a request, deleted once the marks are approved.</summary>
public class MarksProof
{
    public int StudentId { get; set; }
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public byte[] Content { get; set; } = [];
}

/// <summary>One line of the activity log. Names are copied in, so a line still reads correctly after an account is gone.</summary>
public class ActivityEntry
{
    public int Id { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    public int? ActorId { get; set; }
    public string Actor { get; set; } = "";
    public string ActorRole { get; set; } = "";
    public ActivityArea Area { get; set; }
    public string Subject { get; set; } = "";
    public string Detail { get; set; } = "";
}

/// <summary>A single row, with Id 1.</summary>
public class PlacementPolicy
{
    public int Id { get; set; } = 1;
    public double? HigherPackageLpa { get; set; }
    public double? IncreasePercent { get; set; }
    public bool IsSet => HigherPackageLpa != null || IncreasePercent != null;
}

/// <summary>Placement figures typed in for a year from before the college used CampusFlow.</summary>
public class PastYear
{
    public int Year { get; set; }
    public int Students { get; set; }
    public int Placed { get; set; }
    public double? AveragePackage { get; set; }
    public double? HighestPackage { get; set; }
}

public class RecoveryCode
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public string CodeHash { get; set; } = "";
}
