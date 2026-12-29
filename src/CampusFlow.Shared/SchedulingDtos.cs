using System.ComponentModel.DataAnnotations;

namespace CampusFlow.Shared;

public class SlotBatchForm
{
    /// <summary>The most times one request may create, across all panels.</summary>
    public const int MaxSlots = 200;

    public int StageId { get; set; }
    [Required(ErrorMessage = "Set when the first interview starts")] public DateTime? StartsAt { get; set; }
    [Range(5, 240, ErrorMessage = "An interview lasts 5 to 240 minutes")] public int DurationMinutes { get; set; } = 30;
    [Range(0, 240, ErrorMessage = "The gap is 0 to 240 minutes")] public int GapMinutes { get; set; }
    [Range(1, 100, ErrorMessage = "Add 1 to 100 interviews per panel")] public int PerPanel { get; set; } = 8;
    /// <summary>One line per panel: a room, or a meeting link.</summary>
    [Required(ErrorMessage = "Enter a room or meeting link"), StringLength(4000)] public string Places { get; set; } = "";
    public bool Notify { get; set; } = true;
}

public record InterviewSlotDto(int Id, int StageId, DateTime StartsAt, int DurationMinutes, string Place, int? RegistrationId, string? StudentName, string? RollNumber);

/// <summary>RegistrationId is null to free the time.</summary>
public class AssignSlotRequest { public int? RegistrationId { get; set; } }

public record SlotTimeDto(int Id, DateTime StartsAt, int DurationMinutes);

public record BookedSlotDto(int Id, DateTime StartsAt, int DurationMinutes, string Place, bool CanChange);

/// <summary>StageName is null when the student has no interview time to choose or attend.</summary>
public record MyInterviewDto(string? StageName, BookedSlotDto? Booked, List<SlotTimeDto> Free);

public record InterviewToBookDto(int DriveId, string CompanyName, string StageName);
