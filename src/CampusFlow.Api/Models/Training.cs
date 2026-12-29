using CampusFlow.Shared;

namespace CampusFlow.Api.Models;

public class Course
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public string Topic { get; set; } = "";
    public int? DriveId { get; set; }
    public PlacementDrive? Drive { get; set; }
    public int? AssessmentId { get; set; }
    public Assessment? Assessment { get; set; }
    public List<string> Departments { get; set; } = [];
    public List<int> GraduationYears { get; set; } = [];
    public CourseStatus Status { get; set; }
    public int CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? PublishedAt { get; set; }
    public DateTime? LastReminderAt { get; set; }
    public List<Lesson> Lessons { get; set; } = [];
}

/// <summary>A video, a reading, or both. Readings are finished by the student; videos by watching them.</summary>
public class Lesson
{
    public int Id { get; set; }
    public int CourseId { get; set; }
    public int Order { get; set; }
    public string Title { get; set; } = "";
    public string? VideoUrl { get; set; }
    public int DurationSeconds { get; set; }
    public string? Notes { get; set; }
    public string? ResourceUrl { get; set; }
}

public class LessonProgress
{
    public int StudentId { get; set; }
    public int LessonId { get; set; }
    public Lesson Lesson { get; set; } = null!;
    /// <summary>Where playback stopped, for resuming.</summary>
    public double Position { get; set; }
    /// <summary>How far the student has watched without skipping. Completion is based on this.</summary>
    public double Furthest { get; set; }
    public double Duration { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
}
