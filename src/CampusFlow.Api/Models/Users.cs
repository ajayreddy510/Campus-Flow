using CampusFlow.Shared;

namespace CampusFlow.Api.Models;

public class User
{
    public int Id { get; set; }
    public string Email { get; set; } = "";
    public string FullName { get; set; } = "";
    public UserRole Role { get; set; }
    public string? PasswordHash { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime? ActivatedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAt { get; set; }
    public int FailedLogins { get; set; }
    public DateTime? LockedUntil { get; set; }
    /// <summary>Two-step sign-in, for staff. The secret exists but does nothing until the first code is confirmed.</summary>
    public bool TwoStepOn { get; set; }
    public string? TwoStepSecret { get; set; }
    /// <summary>The time step of the last code used, so a code works only once.</summary>
    public long TwoStepLastStep { get; set; }
    public StudentProfile? Student { get; set; }
}

public class StudentProfile
{
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public string RollNumber { get; set; } = "";
    public string Department { get; set; } = "";
    public string Program { get; set; } = "";
    public int GraduationYear { get; set; }
    public double Cgpa { get; set; }
    public double TenthPercent { get; set; }
    public double TwelfthPercent { get; set; }
    public int ActiveBacklogs { get; set; }
    public string? Phone { get; set; }
    public string? PersonalEmail { get; set; }
    public string? Skills { get; set; }
    public string? ResumeUrl { get; set; }
    public string? LinkedInUrl { get; set; }
    public string? GitHubUrl { get; set; }
}

public class RefreshToken
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public string TokenHash { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}

/// <summary>Single-use link token for activating an account or resetting a password.</summary>
public class UserToken
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public string TokenHash { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
}

/// <summary>Server-generated keys (JWT signing, VAPID) kept so tokens survive a redeploy.</summary>
public class AppSecret
{
    public string Name { get; set; } = "";
    public string Value { get; set; } = "";
}
