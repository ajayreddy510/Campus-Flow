using System.ComponentModel.DataAnnotations;

namespace CampusFlow.Shared;

public class LoginRequest
{
    [Required(ErrorMessage = "Enter your email"), EmailAddress(ErrorMessage = "Enter a valid email")]
    public string Email { get; set; } = "";

    [Required(ErrorMessage = "Enter your password")]
    public string Password { get; set; } = "";

    /// <summary>From an authenticator app, or a recovery code. Only for accounts with two-step sign-in.</summary>
    [StringLength(20)] public string? Code { get; set; }
}

public class RefreshRequest
{
    [Required] public string RefreshToken { get; set; } = "";
}

public class ForgotPasswordRequest
{
    [Required(ErrorMessage = "Enter your email"), EmailAddress(ErrorMessage = "Enter a valid email")]
    public string Email { get; set; } = "";
}

/// <summary>Used by both the activation link and the password-reset link.</summary>
public class SetPasswordRequest
{
    [Required] public string Token { get; set; } = "";

    [Required(ErrorMessage = "Choose a password")]
    [StringLength(100, MinimumLength = 8, ErrorMessage = "Use at least 8 characters")]
    public string Password { get; set; } = "";

    [Required(ErrorMessage = "Repeat the password"), Compare(nameof(Password), ErrorMessage = "Passwords do not match")]
    public string ConfirmPassword { get; set; } = "";
}

public class ChangePasswordRequest
{
    [Required(ErrorMessage = "Enter your current password")]
    public string CurrentPassword { get; set; } = "";

    [Required(ErrorMessage = "Choose a new password")]
    [StringLength(100, MinimumLength = 8, ErrorMessage = "Use at least 8 characters")]
    public string NewPassword { get; set; } = "";
}

public record UserDto(int Id, string Email, string FullName, UserRole Role);

/// <summary>A session. After a student's first password there is no session yet: the tokens are empty and ChoosePasswordToken opens the page to choose their own. NeedsCode means the password was right and a two-step code is still needed.</summary>
public record AuthResponse(string AccessToken, DateTime ExpiresAt, string RefreshToken, UserDto User, string? ChoosePasswordToken = null, bool NeedsCode = false);

public record TokenInfoDto(string FullName, string Email, bool IsActivation);

public record MessageResponse(string Message);
