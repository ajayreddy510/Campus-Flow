namespace CampusFlow.Api.Models;

public class InterviewSession
{
    public int Id { get; set; }
    public int StudentId { get; set; }
    public string TrackId { get; set; } = "";
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
    public double? OverallScore { get; set; }
    public List<InterviewAnswer> Answers { get; set; } = [];
}

public class InterviewAnswer
{
    public int Id { get; set; }
    public int SessionId { get; set; }
    public int Order { get; set; }
    public string QuestionId { get; set; } = "";
    public string? Answer { get; set; }
    public int DurationSeconds { get; set; }
    public double? Score { get; set; }
    public List<string> Covered { get; set; } = [];
    public List<string> Missed { get; set; } = [];
    public List<string> Tips { get; set; } = [];
}
