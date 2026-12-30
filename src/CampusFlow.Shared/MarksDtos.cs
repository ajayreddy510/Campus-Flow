using System.ComponentModel.DataAnnotations;

namespace CampusFlow.Shared;

public enum MarksStatus { Pending, Approved, Returned }

public class MarksForm
{
    [Range(0.01, 10, ErrorMessage = "Enter your CGPA, up to 10")] public double Cgpa { get; set; }
    [Range(1, 100, ErrorMessage = "Enter your 10th percentage, from 1 to 100")] public double TenthPercent { get; set; }
    [Range(1, 100, ErrorMessage = "Enter your 12th or diploma percentage, from 1 to 100")] public double TwelfthPercent { get; set; }
    [Range(0, 50, ErrorMessage = "Enter your active backlogs, from 0 to 50")] public int ActiveBacklogs { get; set; }
}

/// <summary>What a student sent. Eligibility uses it only after an officer approves it.</summary>
public record MarksRequestDto(MarksForm Marks, MarksStatus Status, DateTime SubmittedAt, DateTime? ReviewedAt, string? Reason, string? FileName);

/// <summary>Version is the one the officer was looking at, so nobody approves marks they have not seen.</summary>
public record MarksReviewDto(int StudentId, string FullName, string RollNumber, string Department, int GraduationYear, MarksForm Sent, MarksForm Current, DateTime SubmittedAt, string FileName, string ContentType, int Version);

public class MarksDecision
{
    public int Version { get; set; }
    public bool Approve { get; set; }
    [StringLength(300)] public string? Reason { get; set; }
}

public record SignInRowDto(string Department, int Students, int SignedIn, int WithMarks);

public record SignInProgressDto(List<SignInRowDto> Departments, List<int> Years);
