using CampusFlow.Shared;

namespace CampusFlow.Api.Models;

public class Assessment
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public int? DriveId { get; set; }
    public PlacementDrive? Drive { get; set; }
    public int DurationMinutes { get; set; }
    public double PassPercent { get; set; }
    public double NegativeMarkPercent { get; set; }
    public int MaxAttempts { get; set; }
    public bool ShuffleQuestions { get; set; }
    public bool RevealAnswers { get; set; }
    public DateTime? OpensAt { get; set; }
    public DateTime? ClosesAt { get; set; }
    public AssessmentStatus Status { get; set; }
    public int CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<Question> Questions { get; set; } = [];
    public List<AssessmentAttempt> Attempts { get; set; } = [];
}

public class Question
{
    public int Id { get; set; }
    public int AssessmentId { get; set; }
    public int Order { get; set; }
    public QuestionType Type { get; set; }
    public string Text { get; set; } = "";
    public List<string> Options { get; set; } = [];
    public List<int> CorrectOptions { get; set; } = [];
    public string? CorrectText { get; set; }
    public double Marks { get; set; }
    public string? Explanation { get; set; }
}

public class AssessmentAttempt
{
    public int Id { get; set; }
    public int AssessmentId { get; set; }
    public Assessment Assessment { get; set; } = null!;
    public int StudentId { get; set; }
    public StudentProfile Student { get; set; } = null!;
    /// <summary>1-based; unique per student and assessment so parallel starts cannot exceed the limit.</summary>
    public int Number { get; set; }
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime DueAt { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public double Score { get; set; }
    public double MaxScore { get; set; }
    public bool Passed { get; set; }
    public int FocusLosses { get; set; }
    public List<AttemptAnswer> Answers { get; set; } = [];
}

public class AttemptAnswer
{
    public int Id { get; set; }
    public int AttemptId { get; set; }
    public int QuestionId { get; set; }
    public List<int> SelectedOptions { get; set; } = [];
    public string? TextAnswer { get; set; }
    public double Awarded { get; set; }
    public bool IsCorrect { get; set; }
}
