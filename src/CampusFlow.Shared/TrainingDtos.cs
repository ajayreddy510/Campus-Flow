using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace CampusFlow.Shared;

/// <summary>Subject of a course. Ids shared with mock interview tracks let a low score suggest training.</summary>
public record TrainingTopic(string Id, string Name);

public class CourseForm
{
    [Required(ErrorMessage = "Give the course a title"), StringLength(150)] public string Title { get; set; } = "";
    [StringLength(4000)] public string? Description { get; set; }
    [Required] public string Topic { get; set; } = "aptitude";
    /// <summary>When set, only candidates registered for this drive can see it.</summary>
    public int? DriveId { get; set; }
    /// <summary>Test that goes with the course. Students who score below its pass mark are pointed here.</summary>
    public int? AssessmentId { get; set; }
    public List<string> Departments { get; set; } = [];
    public List<int> GraduationYears { get; set; } = [];
    public List<LessonForm> Lessons { get; set; } = [];
}

public class LessonForm
{
    public int? Id { get; set; }
    [StringLength(150)] public string Title { get; set; } = "";
    [StringLength(500)] public string? VideoUrl { get; set; }
    /// <summary>Read from the video when the officer adds it, so students cannot misreport it. 0 when unknown.</summary>
    [Range(0, 43200)] public int DurationSeconds { get; set; }
    [StringLength(20000)] public string? Notes { get; set; }
    [StringLength(500)] public string? ResourceUrl { get; set; }
}

public record CourseDetailDto(int Id, CourseStatus Status, int Learners, CourseForm Form);
public class CourseStatusRequest { public CourseStatus Status { get; set; } }

public record CourseSummaryDto(
    int Id, string Title, string? Description, string Topic, string? DriveName, CourseStatus Status, int LessonCount, int TotalSeconds,
    int Learners, int LessonsDone, bool Started, string? Reason)
{
    public bool Completed => LessonCount > 0 && LessonsDone >= LessonCount;
}

public record LessonProgressDto(int Position, int Furthest, int Duration, bool Completed);
public record LessonDto(int Id, int Number, string Title, string? VideoUrl, int DurationSeconds, string? Notes, string? ResourceUrl, LessonProgressDto? Progress);
public record RelatedTestDto(int Id, string Title, double PassPercent, double? BestPercent, bool Passed);
public record LearnDto(int Id, string Title, string? Description, string Topic, string? DriveName, List<LessonDto> Lessons, RelatedTestDto? Test);

public class LessonProgressRequest
{
    [Range(0, 43200)] public double Position { get; set; }
    [Range(0, 43200)] public double Duration { get; set; }
    /// <summary>Seconds of video actually played since the last report.</summary>
    [Range(0, 43200)] public double Played { get; set; }
}

public record LearnerRow(int StudentId, string FullName, string RollNumber, string Department, int LessonsDone, DateTime? LastActivity, bool Completed, double? TestPercent);
public record LessonStatDto(int Number, string Title, int Completed);
public record CourseReportDto(
    string Title, CourseStatus Status, int LessonCount, int Assigned, int Started, int Completed, string? TestTitle, DateTime? LastReminderAt,
    List<LessonStatDto> Lessons, List<LearnerRow> Rows);

/// <summary>Understands the video links a lesson can use: YouTube, or a direct https link to an MP4 or WebM file.</summary>
public static partial class VideoLink
{
    [GeneratedRegex("^[A-Za-z0-9_-]{11}$")] private static partial Regex IdPattern();

    public static string? YouTubeId(string? url)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return null;
        var host = u.Host.ToLowerInvariant();
        foreach (var prefix in new[] { "www.", "m." }) if (host.StartsWith(prefix)) host = host[prefix.Length..];
        var parts = u.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var id = host switch
        {
            "youtu.be" => parts.FirstOrDefault(),
            "youtube.com" or "youtube-nocookie.com" when parts is ["watch"] => u.Query.TrimStart('?').Split('&').FirstOrDefault(q => q.StartsWith("v="))?[2..],
            "youtube.com" or "youtube-nocookie.com" when parts is ["embed" or "shorts" or "live", _, ..] => parts[1],
            _ => null
        };
        return id != null && IdPattern().IsMatch(id) ? id : null;
    }

    /// <summary>The link in one standard form, or null when it cannot be played here.</summary>
    public static string? Normalise(string? url)
    {
        if (YouTubeId(url) is { } id) return $"https://www.youtube.com/watch?v={id}";
        return Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u) && u.Scheme == "https" && u.AbsolutePath.ToLowerInvariant() is var p && (p.EndsWith(".mp4") || p.EndsWith(".webm"))
            ? u.AbsoluteUri : null;
    }
}
