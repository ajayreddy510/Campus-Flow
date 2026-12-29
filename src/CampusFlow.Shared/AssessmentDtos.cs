using System.ComponentModel.DataAnnotations;

namespace CampusFlow.Shared;

public class AssessmentForm
{
    [Required(ErrorMessage = "Give the assessment a title"), StringLength(150)]
    public string Title { get; set; } = "";
    [StringLength(4000)] public string? Description { get; set; }
    /// <summary>When set, only candidates registered for this drive can take it.</summary>
    public int? DriveId { get; set; }
    [Range(1, 300, ErrorMessage = "Duration must be 1 to 300 minutes")] public int DurationMinutes { get; set; } = 30;
    [Range(0, 100)] public double PassPercent { get; set; } = 40;
    [Range(0, 100)] public double NegativeMarkPercent { get; set; }
    [Range(1, 10)] public int MaxAttempts { get; set; } = 1;
    public bool ShuffleQuestions { get; set; } = true;
    public bool RevealAnswers { get; set; } = true;
    public DateTime? OpensAt { get; set; }
    public DateTime? ClosesAt { get; set; }
    public List<QuestionForm> Questions { get; set; } = [];
}

public class QuestionForm
{
    public QuestionType Type { get; set; }
    [Required(ErrorMessage = "Every question needs text"), StringLength(4000)]
    public string Text { get; set; } = "";
    public List<string> Options { get; set; } = [];
    public List<int> CorrectOptions { get; set; } = [];
    /// <summary>Numeric answer, or accepted short answers separated by "|".</summary>
    [StringLength(500)] public string? CorrectText { get; set; }
    [Range(0.25, 100)] public double Marks { get; set; } = 1;
    [StringLength(2000)] public string? Explanation { get; set; }
}

public record AssessmentSummaryDto(
    int Id, string Title, string? Description, int? DriveId, string? DriveName, int DurationMinutes,
    int QuestionCount, double TotalMarks, double PassPercent, double NegativeMarkPercent, int MaxAttempts,
    DateTime? OpensAt, DateTime? ClosesAt, AssessmentStatus Status, int AttemptCount,
    List<AttemptSummaryDto> MyAttempts, bool CanStart, string? BlockedReason);

public record AssessmentDetailDto(int Id, AssessmentStatus Status, int AttemptCount, AssessmentForm Form);

public class AssessmentStatusRequest { public AssessmentStatus Status { get; set; } }

public record AttemptSummaryDto(int Id, DateTime StartedAt, DateTime? SubmittedAt, double Score, double MaxScore, bool Passed);

public record AttemptQuestionDto(int Id, int Number, QuestionType Type, string Text, List<string> Options, double Marks, List<int> SelectedOptions, string? TextAnswer);

public record AttemptDto(int Id, int AssessmentId, string Title, DateTime DueAt, int SecondsLeft, double NegativeMarkPercent, List<AttemptQuestionDto> Questions);

public class SaveAnswerRequest
{
    public int QuestionId { get; set; }
    public List<int> SelectedOptions { get; set; } = [];
    [StringLength(1000)] public string? TextAnswer { get; set; }
}

public record AnswerReviewDto(
    int Number, QuestionType Type, string Text, List<string> Options, List<int> SelectedOptions, string? TextAnswer,
    double Marks, double Awarded, bool IsCorrect, List<int>? CorrectOptions, string? CorrectText, string? Explanation);

public record AttemptResultDto(
    int Id, string Title, double Score, double MaxScore, double Percent, bool Passed, double PassPercent,
    DateTime StartedAt, DateTime SubmittedAt, bool AnswersRevealed, List<AnswerReviewDto> Answers);

public record AttemptReportRow(
    int AttemptId, string FullName, string RollNumber, string Department, DateTime StartedAt, DateTime? SubmittedAt,
    double Score, double MaxScore, bool Passed, int FocusLosses);

public record QuestionStatDto(int Number, string Text, int Answered, int Correct);

public record AssessmentReportDto(string Title, int Attempts, int Submitted, double AveragePercent, double PassRate, List<AttemptReportRow> Rows, List<QuestionStatDto> Questions);
