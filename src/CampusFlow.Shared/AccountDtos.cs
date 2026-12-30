using System.ComponentModel.DataAnnotations;

namespace CampusFlow.Shared;

public class StudentForm
{
    [Required(ErrorMessage = "Name is required"), StringLength(150)] public string FullName { get; set; } = "";
    [Required(ErrorMessage = "Email is required"), EmailAddress, StringLength(200)] public string Email { get; set; } = "";
    [Required(ErrorMessage = "Roll number is required"), StringLength(40)] public string RollNumber { get; set; } = "";
    [Required(ErrorMessage = "Choose a department"), StringLength(60)] public string Department { get; set; } = "";
    [Required, StringLength(40)] public string Program { get; set; } = "B.Tech";
    [Range(2000, 2100, ErrorMessage = "Enter a valid graduation year")] public int GraduationYear { get; set; } = DateTime.UtcNow.Year + 1;
    /// <summary>Marks of 0 mean they have not been added yet.</summary>
    [Range(0, 10, ErrorMessage = "CGPA is out of 10")] public double Cgpa { get; set; }
    [Range(0, 100)] public double TenthPercent { get; set; }
    [Range(0, 100)] public double TwelfthPercent { get; set; }
    [Range(0, 50)] public int ActiveBacklogs { get; set; }
    [StringLength(20)] public string? Phone { get; set; }
    [EmailAddress(ErrorMessage = "Enter a valid personal email"), StringLength(200)] public string? PersonalEmail { get; set; }
}

public class OfficerForm
{
    [Required(ErrorMessage = "Name is required"), StringLength(150)] public string FullName { get; set; } = "";
    [Required(ErrorMessage = "Email is required"), EmailAddress, StringLength(200)] public string Email { get; set; } = "";
}

/// <summary>What is left of the sample data. Drives are those the sample officer created.</summary>
public record SampleDataDto(int Students, bool Officer, List<string> Drives);

public record AccountDto(int Id, string FullName, string Email, UserRole Role, bool IsActive, bool IsActivated, DateTime CreatedAt, DateTime? LastLoginAt, bool TwoStepOn);

public record StudentAccountDto(AccountDto Account, StudentForm Academic, bool Placed);

/// <summary>Link is always returned to staff so accounts work even before email is configured.</summary>
public record AccountLinkDto(string Link, DateTime ExpiresAt, bool EmailQueued);

public record PagedResult<T>(List<T> Items, int Total, int Page, int PageSize);

public class ProfileForm
{
    [StringLength(20)] public string? Phone { get; set; }
    [StringLength(500)] public string? Skills { get; set; }
    [StringLength(300), Url(ErrorMessage = "Enter a full URL, starting with https://")] public string? ResumeUrl { get; set; }
    [StringLength(300), Url(ErrorMessage = "Enter a full URL, starting with https://")] public string? LinkedInUrl { get; set; }
    [StringLength(300), Url(ErrorMessage = "Enter a full URL, starting with https://")] public string? GitHubUrl { get; set; }
}

public record StudentProfileDto(StudentForm Academic, ProfileForm Profile, bool Placed, ResumeFileDto? Resume, MarksRequestDto? Marks);

public record ResumeFileDto(string FileName, int Size, DateTime UploadedAt)
{
    public const int MaxBytes = 2 * 1024 * 1024;
}
