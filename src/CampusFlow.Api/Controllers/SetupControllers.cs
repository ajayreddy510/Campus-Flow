using CampusFlow.Api.Core;
using CampusFlow.Api.Services;
using CampusFlow.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CampusFlow.Api.Controllers;

[ApiController, Route("api/v1/me/marks"), Authorize(Policies.Student)]
public class MyMarksController(MarksService marks) : ControllerBase
{
    [HttpPost, RequestSizeLimit(PdfFile.RequestLimit)] public Task<MarksRequestDto> Submit([FromForm] MarksForm form, IFormFile? file) => marks.SubmitAsync(User.Id(), form, file);
    [HttpGet("file")] public async Task<IActionResult> Mine() { var (content, type, name) = await marks.FileAsync(User.Id()); return File(content, type, name); }
}

[ApiController, Route("api/v1/admin/marks"), Authorize(Policies.Staff)]
public class MarksController(MarksService marks) : ControllerBase
{
    [HttpGet] public Task<PagedResult<MarksReviewDto>> Waiting([FromQuery] string? search, [FromQuery] string? department, [FromQuery] int page = 1) => marks.WaitingAsync(search, department, page);
    [HttpPost("{studentId:int}")] public Task Decide(int studentId, MarksDecision decision) => marks.DecideAsync(studentId, decision);
    [HttpGet("{studentId:int}/file")] public async Task<IActionResult> Marksheet(int studentId) { var (content, type, name) = await marks.FileAsync(studentId); return File(content, type, name); }
}

[ApiController, Route("api/v1/me/two-step"), Authorize(Policies.Staff), EnableRateLimiting("auth")]
public class TwoStepController(AuthService auth) : ControllerBase
{
    [HttpGet] public Task<TwoStepStatusDto> Status() => auth.TwoStepStatusAsync(User.Id());
    [HttpPost("start")] public Task<TwoStepSetupDto> Start(PasswordRequest req) => auth.StartTwoStepAsync(User.Id(), req.Password);
    [HttpPost("confirm")] public Task<TwoStepOnDto> Confirm(TwoStepCodeRequest req) => auth.ConfirmTwoStepAsync(User.Id(), req);
    [HttpPost("off")] public Task Off(TwoStepCodeRequest req) => auth.StopTwoStepAsync(User.Id(), req);
}

[ApiController, Route("api/v1/admin")]
public class SetupController(SetupService setup, AdminService admin) : ControllerBase
{
    [HttpGet("rules"), Authorize(Policies.Staff)] public Task<PlacementRulesForm> Rules() => setup.RulesAsync();
    [HttpPut("rules"), Authorize(Policies.Admin)] public Task SaveRules(PlacementRulesForm form) => setup.SaveRulesAsync(form);
    [HttpGet("activity"), Authorize(Policies.Admin)] public Task<PagedResult<ActivityDto>> Activity([FromQuery] string? search, [FromQuery] ActivityArea? area, [FromQuery] int page = 1) => setup.ActivityAsync(search, area, page);
    [HttpPost("reports/past-years"), Authorize(Policies.Staff)] public Task SavePastYear(PastYearForm form) => setup.SavePastYearAsync(form);
    [HttpDelete("reports/past-years/{year:int}"), Authorize(Policies.Staff)] public Task DeletePastYear(int year) => setup.DeletePastYearAsync(year);
    [HttpPost("accounts/{id:int}/two-step-off"), Authorize(Policies.Admin)] public Task TwoStepOff(int id) => admin.TurnOffTwoStepAsync(id, User.Id());

    [HttpGet("sign-ins"), Authorize(Policies.Staff)] public Task<SignInProgressDto> SignIns([FromQuery] int? year) => admin.SignInsAsync(year);
    [HttpGet("sign-ins/export"), Authorize(Policies.Staff)]
    public async Task<IActionResult> NotSignedIn([FromQuery] int? year) => File(await admin.NotSignedInAsync(year), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "not-signed-in.xlsx");
}
