using System.ComponentModel.DataAnnotations;

namespace CampusFlow.Shared;

public enum ActivityArea { Students, Marks, Results, Offers, Drives, Accounts, Settings }

public record ActivityDto(int Id, DateTime At, string Actor, string ActorRole, ActivityArea Area, string Subject, string Detail);

/// <summary>When a student who holds an offer may still register. With both empty they may not, except where a drive allows it.</summary>
public class PlacementRulesForm
{
    [Range(0.1, 1000, ErrorMessage = "Enter a package above 0, in lakhs per annum")] public double? HigherPackageLpa { get; set; }
    [Range(1, 1000, ErrorMessage = "Enter a percentage from 1 to 1000")] public double? IncreasePercent { get; set; }
}

public class PasswordRequest
{
    [Required(ErrorMessage = "Enter your password")] public string Password { get; set; } = "";
}

public class TwoStepCodeRequest
{
    [Required(ErrorMessage = "Enter your password")] public string Password { get; set; } = "";
    [Required(ErrorMessage = "Enter the code"), StringLength(20)] public string Code { get; set; } = "";
}

public record TwoStepStatusDto(bool On, int RecoveryCodesLeft);

/// <summary>QrImage is a data address that can be used directly as an image source.</summary>
public record TwoStepSetupDto(string Secret, string QrImage);

/// <summary>Recovery codes are shown once and stored only as hashes.</summary>
public record TwoStepOnDto(List<string> RecoveryCodes, AuthResponse Auth);

/// <summary>Skills named in a drive's description, split by whether the student's profile or resume mentions them.</summary>
public record SkillMatchDto(List<string> Have, List<string> Missing, bool HasResume, bool ResumeReadable);
