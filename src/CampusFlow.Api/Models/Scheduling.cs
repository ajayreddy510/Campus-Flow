namespace CampusFlow.Api.Models;

/// <summary>One interview time with one panel. RegistrationId is empty until a candidate takes it.</summary>
public class InterviewSlot
{
    public int Id { get; set; }
    public int DriveId { get; set; }
    public PlacementDrive Drive { get; set; } = null!;
    public int StageId { get; set; }
    public DriveStage Stage { get; set; } = null!;
    public DateTime StartsAt { get; set; }
    public int DurationMinutes { get; set; }
    public string Place { get; set; } = "";
    public int? RegistrationId { get; set; }
    public DriveRegistration? Registration { get; set; }
    public bool ReminderSent { get; set; }

    public DateTime EndsAt => StartsAt.AddMinutes(DurationMinutes);
}

/// <summary>Kept in the database, because the disk on Render's free plan is wiped on every deploy.</summary>
public class ResumeFile
{
    public int StudentId { get; set; }
    public string FileName { get; set; } = "";
    public int Size { get; set; }
    public byte[] Content { get; set; } = [];
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
    /// <summary>Skills read from the PDF, separated by "|". Null when it has not been read; empty when nothing was found.</summary>
    public string? FoundSkills { get; set; }
    public bool Readable { get; set; }
}
