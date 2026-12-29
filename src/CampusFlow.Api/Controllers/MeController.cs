using CampusFlow.Api.Core;
using CampusFlow.Api.Services;
using CampusFlow.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CampusFlow.Api.Controllers;

[ApiController, Route("api/v1/me"), Authorize]
public class MeController(DashboardService dashboards, AdminService admin, NotificationService notifications, PushService push, ResumeService resumes) : ControllerBase
{
    [HttpGet("dashboard"), Authorize(Policies.Student)] public Task<StudentDashboardDto> Dashboard() => dashboards.StudentAsync(User.Id());
    [HttpGet("profile"), Authorize(Policies.Student)] public Task<StudentProfileDto> Profile() => admin.ProfileAsync(User.Id());
    [HttpPut("profile"), Authorize(Policies.Student)] public Task UpdateProfile(ProfileForm form) => admin.UpdateProfileAsync(User.Id(), form);

    [HttpPost("resume"), Authorize(Policies.Student), RequestSizeLimit(ResumeFileDto.MaxBytes + 100_000)] public Task<ResumeFileDto> UploadResume(IFormFile? file) => resumes.SaveAsync(User.Id(), file);
    [HttpDelete("resume"), Authorize(Policies.Student)] public Task DeleteResume() => resumes.DeleteAsync(User.Id());
    [HttpGet("resume"), Authorize(Policies.Student)]
    public async Task<IActionResult> Resume() { var (content, name) = await resumes.GetAsync(User.Id()); return File(content, "application/pdf", name); }

    [HttpGet("notifications")] public Task<NotificationListDto> Notifications([FromQuery] int take = 50) => notifications.ListAsync(User.Id(), take);
    [HttpPost("notifications/read")] public Task ReadAll() => notifications.MarkReadAsync(User.Id(), null);
    [HttpPost("notifications/{id:int}/read")] public Task Read(int id) => notifications.MarkReadAsync(User.Id(), id);

    [HttpGet("push-key")] public PushKeyDto PushKey() => new(push.PublicKey);
    [HttpPost("push")] public Task Subscribe(PushSubscriptionRequest req) => notifications.SubscribeAsync(User.Id(), req);
    [HttpDelete("push")] public Task Unsubscribe([FromQuery] string endpoint) => notifications.UnsubscribeAsync(User.Id(), endpoint);
}
