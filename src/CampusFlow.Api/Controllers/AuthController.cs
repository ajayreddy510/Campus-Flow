using CampusFlow.Api.Core;
using CampusFlow.Api.Services;
using CampusFlow.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CampusFlow.Api.Controllers;

[ApiController, Route("api/v1/auth"), EnableRateLimiting("auth")]
public class AuthController(AuthService auth) : ControllerBase
{
    [HttpPost("login")] public Task<AuthResponse> Login(LoginRequest req) => auth.LoginAsync(req);
    [HttpPost("refresh"), EnableRateLimiting("unlimited")] public Task<AuthResponse> Refresh(RefreshRequest req) => auth.RefreshAsync(req.RefreshToken);
    [HttpPost("logout"), EnableRateLimiting("unlimited")] public Task Logout(RefreshRequest req) => auth.LogoutAsync(req.RefreshToken);
    [HttpGet("link")] public Task<TokenInfoDto> Link([FromQuery] string token) => auth.InspectLinkAsync(token);
    [HttpPost("set-password")] public Task<AuthResponse> SetPassword(SetPasswordRequest req) => auth.SetPasswordAsync(req);

    [HttpPost("forgot-password"), EnableRateLimiting("reset-link")]
    public async Task<MessageResponse> ForgotPassword(ForgotPasswordRequest req)
    {
        await auth.ForgotPasswordAsync(req.Email);
        return new("If that email has an account, a reset link is on its way. If nothing arrives, ask the placement office for a link.");
    }

    [HttpPost("change-password"), Authorize]
    public Task<AuthResponse> ChangePassword(ChangePasswordRequest req) => auth.ChangePasswordAsync(User.Id(), req);
}

[ApiController]
public class JwksController(SigningKeyService keys) : ControllerBase
{
    [HttpGet("/.well-known/jwks.json")] public object Jwks() => keys.PublicJwks();
}
