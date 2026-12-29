using System.ComponentModel.DataAnnotations;

namespace CampusFlow.Shared;

public record InterviewTrackDto(string Id, string Name, string Description, int QuestionCount);

public class StartInterviewRequest
{
    [Required] public string TrackId { get; set; } = "";
    [Range(1, 7)] public int QuestionCount { get; set; } = 5;
}

public class SubmitInterviewAnswerRequest
{
    public int AnswerId { get; set; }
    [StringLength(8000)] public string Answer { get; set; } = "";
    [Range(0, 3600)] public int DurationSeconds { get; set; }
}

public record InterviewAnswerDto(
    int Id, int Number, string Question, string? Answer, int DurationSeconds, double? Score,
    List<string> Covered, List<string> Missed, List<string> Tips, string? ModelAnswer);

public record InterviewSessionDto(int Id, string TrackName, DateTime StartedAt, DateTime? CompletedAt, double? OverallScore, List<InterviewAnswerDto> Answers);

public record InterviewHistoryDto(int Id, string TrackName, DateTime StartedAt, DateTime? CompletedAt, double? OverallScore, int Answered, int Total);
