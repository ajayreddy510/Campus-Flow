using CampusFlow.Api.Core;
using CampusFlow.Api.Services;
using CampusFlow.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CampusFlow.Api.Controllers;

[ApiController, Route("api/v1/admin"), Authorize(Policies.Staff)]
public class AdminController(AdminService admin, DashboardService dashboards, BroadcastService broadcasts, NotificationService notifications, ResumeService resumes, ReportService reports) : ControllerBase
{
    [HttpGet("analytics")] public Task<AnalyticsDto> Analytics([FromQuery] int? year) => dashboards.AnalyticsAsync(year);

    [HttpGet("reports/placement")] public Task<PlacementReportDto> Report([FromQuery] int? year, [FromQuery] string? department) => reports.BuildAsync(year, department);
    [HttpGet("reports/placement/export")]
    public async Task<IActionResult> ExportReport([FromQuery] int? year, [FromQuery] string? department)
    {
        var (content, name) = await reports.ExportAsync(year, department);
        return File(content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name);
    }

    [HttpGet("students")]
    public Task<PagedResult<StudentAccountDto>> Students([FromQuery] string? search, [FromQuery] string? department, [FromQuery] int? year, [FromQuery] string? status, [FromQuery] int page = 1) =>
        admin.StudentsAsync(search, department, year, status, page);
    [HttpPost("students")] public Task<AccountLinkDto> CreateStudent(StudentForm form) => admin.CreateStudentAsync(form);
    [HttpPut("students/{id:int}")] public Task UpdateStudent(int id, StudentForm form) => admin.UpdateStudentAsync(id, form);
    [HttpGet("students/{id:int}/resume")]
    public async Task<IActionResult> Resume(int id) { var (content, name) = await resumes.GetAsync(id); return File(content, "application/pdf", name); }
    [HttpPost("students/import"), RequestSizeLimit(TabularFile.MaxBytes + 100_000)]
    public Task<ImportResultDto> ImportStudents(IFormFile? file, [FromQuery] bool commit) => admin.ImportStudentsAsync(file, commit);
    [HttpGet("students/import/template")]
    public IActionResult StudentTemplate() => File(AdminService.StudentTemplate(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "students-template.xlsx");

    [HttpGet("staff"), Authorize(Policies.Admin)] public Task<List<AccountDto>> Staff() => admin.StaffAsync();
    [HttpPost("staff"), Authorize(Policies.Admin)] public Task<AccountLinkDto> CreateStaff(OfficerForm form) => admin.CreateStaffAsync(form);

    [HttpGet("sample-data"), Authorize(Policies.Admin)] public Task<SampleDataDto> SampleData() => admin.SampleDataAsync();
    [HttpDelete("sample-data"), Authorize(Policies.Admin)] public Task RemoveSampleData([FromQuery] bool withOfficer) => admin.RemoveSampleDataAsync(withOfficer);

    [HttpPost("accounts/{id:int}/activate")] public Task Activate(int id) => admin.SetActiveAsync(id, true, User.Id(), User.IsAdmin());
    [HttpPost("accounts/{id:int}/deactivate")] public Task Deactivate(int id) => admin.SetActiveAsync(id, false, User.Id(), User.IsAdmin());
    [HttpPost("accounts/{id:int}/link")] public Task<AccountLinkDto> Link(int id) => admin.NewLinkAsync(id, User.IsAdmin());

    [HttpGet("broadcasts")] public Task<List<BroadcastDto>> Broadcasts() => broadcasts.HistoryAsync();
    [HttpPost("broadcasts")] public async Task<CountDto> Send(BroadcastForm form) => new(await broadcasts.SendAsync(form, User.Id()));
    /// <summary>Counts recipients without requiring a finished message.</summary>
    [HttpPost("broadcasts/count")] public async Task<CountDto> Count(AudienceRequest req) => new(await broadcasts.CountAsync(req.ToForm()));
    [HttpGet("delivery")] public Task<DeliveryStatusDto> Delivery() => notifications.DeliveryStatusAsync();
}
