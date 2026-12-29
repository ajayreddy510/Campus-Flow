using CampusFlow.Api.Core;
using CampusFlow.Api.Services;
using CampusFlow.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CampusFlow.Api.Controllers;

[ApiController, Route("api/v1/assessments"), Authorize]
public class AssessmentsController(AssessmentService assessments) : ControllerBase
{
    [HttpGet]
    public Task<List<AssessmentSummaryDto>> List() =>
        User.IsInRole(nameof(UserRole.Student)) ? assessments.ListForStudentAsync(User.Id()) : assessments.ListForStaffAsync();

    [HttpGet("{id:int}"), Authorize(Policies.Staff)] public Task<AssessmentDetailDto> Get(int id) => assessments.GetAsync(id);
    [HttpPost, Authorize(Policies.Staff)] public Task<int> Create(AssessmentForm form) => assessments.CreateAsync(form, User.Id());
    [HttpPut("{id:int}"), Authorize(Policies.Staff)] public Task Update(int id, AssessmentForm form) => assessments.UpdateAsync(id, form);
    [HttpPost("{id:int}/status"), Authorize(Policies.Staff)] public Task Status(int id, AssessmentStatusRequest req) => assessments.ChangeStatusAsync(id, req.Status);
    [HttpDelete("{id:int}"), Authorize(Policies.Staff)] public Task Delete(int id) => assessments.DeleteAsync(id);
    [HttpGet("{id:int}/report"), Authorize(Policies.Staff)] public Task<AssessmentReportDto> Report(int id) => assessments.ReportAsync(id);
    [HttpGet("{id:int}/report/export"), Authorize(Policies.Staff)]
    public async Task<IActionResult> Export(int id) => File(await assessments.ExportAsync(id), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"assessment-{id}-results.xlsx");

    [HttpPost("{id:int}/start"), Authorize(Policies.Student)] public Task<AttemptDto> Start(int id) => assessments.StartAsync(id, User.Id());
    [HttpGet("attempts/{id:int}"), Authorize(Policies.Student)] public Task<AttemptDto> Attempt(int id) => assessments.AttemptAsync(id, User.Id());
    [HttpPut("attempts/{id:int}/answers"), Authorize(Policies.Student)] public Task Answer(int id, SaveAnswerRequest req) => assessments.SaveAnswerAsync(id, User.Id(), req);
    [HttpPost("attempts/{id:int}/focus-loss"), Authorize(Policies.Student)] public Task FocusLoss(int id) => assessments.RecordFocusLossAsync(id, User.Id());
    [HttpPost("attempts/{id:int}/submit"), Authorize(Policies.Student)] public Task<AttemptResultDto> Submit(int id) => assessments.SubmitAsync(id, User.Id());
    [HttpGet("attempts/{id:int}/result"), Authorize(Policies.Student)] public Task<AttemptResultDto> Result(int id) => assessments.ResultAsync(id, User.Id());
}

[ApiController, Route("api/v1/interviews"), Authorize(Policies.Student)]
public class InterviewsController(InterviewService interviews) : ControllerBase
{
    [HttpGet("tracks")] public List<InterviewTrackDto> Tracks() => InterviewService.Tracks();
    [HttpGet] public Task<List<InterviewHistoryDto>> History() => interviews.HistoryAsync(User.Id());
    [HttpPost] public Task<InterviewSessionDto> Start(StartInterviewRequest req) => interviews.StartAsync(User.Id(), req);
    [HttpGet("{id:int}")] public Task<InterviewSessionDto> Get(int id) => interviews.GetAsync(id, User.Id());
    [HttpPost("{id:int}/answers")] public Task<InterviewAnswerDto> Answer(int id, SubmitInterviewAnswerRequest req) => interviews.AnswerAsync(id, User.Id(), req);
    [HttpPost("{id:int}/finish")] public Task<InterviewSessionDto> Finish(int id) => interviews.FinishAsync(id, User.Id());
}
