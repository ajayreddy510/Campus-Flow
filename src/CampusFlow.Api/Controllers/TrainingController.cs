using CampusFlow.Api.Core;
using CampusFlow.Api.Services;
using CampusFlow.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CampusFlow.Api.Controllers;

[ApiController, Route("api/v1/training"), Authorize]
public class TrainingController(TrainingService training) : ControllerBase
{
    [HttpGet]
    public Task<List<CourseSummaryDto>> List() =>
        User.IsInRole(nameof(UserRole.Student)) ? training.ListForStudentAsync(User.Id()) : training.ListForStaffAsync();

    [HttpGet("{id:int}"), Authorize(Policies.Staff)] public Task<CourseDetailDto> Get(int id) => training.GetAsync(id);
    [HttpPost, Authorize(Policies.Staff)] public Task<int> Create(CourseForm form) => training.CreateAsync(form, User.Id());
    [HttpPut("{id:int}"), Authorize(Policies.Staff)] public Task Update(int id, CourseForm form) => training.UpdateAsync(id, form);
    [HttpPost("{id:int}/status"), Authorize(Policies.Staff)] public Task Status(int id, CourseStatusRequest req) => training.ChangeStatusAsync(id, req.Status);
    [HttpDelete("{id:int}"), Authorize(Policies.Staff)] public Task Delete(int id) => training.DeleteAsync(id);
    [HttpGet("{id:int}/report"), Authorize(Policies.Staff)] public Task<CourseReportDto> Report(int id) => training.ReportAsync(id);
    [HttpGet("{id:int}/report/export"), Authorize(Policies.Staff)]
    public async Task<IActionResult> Export(int id) => File(await training.ExportAsync(id), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"training-{id}-progress.xlsx");
    [HttpPost("{id:int}/remind"), Authorize(Policies.Staff)] public async Task<CountDto> Remind(int id) => new(await training.RemindAsync(id));

    [HttpGet("{id:int}/learn"), Authorize(Policies.Student)] public Task<LearnDto> Learn(int id) => training.LearnAsync(id, User.Id());
    [HttpPost("lessons/{id:int}/progress"), Authorize(Policies.Student)] public Task<LessonProgressDto> Progress(int id, LessonProgressRequest req) => training.WatchAsync(id, User.Id(), req);
    [HttpPost("lessons/{id:int}/complete"), Authorize(Policies.Student)] public Task<LessonProgressDto> Complete(int id) => training.FinishReadingAsync(id, User.Id());
}
