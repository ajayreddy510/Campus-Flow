using CampusFlow.Api.Core;
using CampusFlow.Api.Services;
using CampusFlow.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CampusFlow.Api.Controllers;

[ApiController, Route("api/v1/drives"), Authorize]
public class DrivesController(PlacementDriveService drives, StageImportService imports) : ControllerBase
{
    private const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private bool IsStudent => User.IsInRole(nameof(UserRole.Student));

    [HttpGet] public Task<List<DriveSummaryDto>> List() => IsStudent ? drives.ListForStudentAsync(User.Id()) : drives.ListForStaffAsync();
    [HttpGet("{id:int}")] public Task<DriveDetailDto> Get(int id) => IsStudent ? drives.GetForStudentAsync(id, User.Id()) : drives.GetForStaffAsync(id);

    [HttpGet("applications"), Authorize(Policies.Student)] public Task<List<MyApplicationDto>> Applications() => drives.ApplicationsAsync(User.Id());
    [HttpPost("{id:int}/register"), Authorize(Policies.Student)] public Task Register(int id) => drives.RegisterAsync(id, User.Id());
    [HttpPost("{id:int}/withdraw"), Authorize(Policies.Student)] public Task Withdraw(int id) => drives.WithdrawAsync(id, User.Id());
    [HttpPost("{id:int}/decline"), Authorize(Policies.Student)] public Task Decline(int id, DeclineRequest req) => drives.DeclineAsync(id, User.Id(), req.Reason);

    [HttpPost, Authorize(Policies.Staff)] public Task<int> Create(DriveForm form) => drives.CreateAsync(form, User.Id());
    [HttpPut("{id:int}"), Authorize(Policies.Staff)] public Task Update(int id, DriveForm form) => drives.UpdateAsync(id, form);
    [HttpPost("{id:int}/status"), Authorize(Policies.Staff)] public Task Status(int id, DriveStatusRequest req) => drives.ChangeStatusAsync(id, req.Status);
    [HttpDelete("{id:int}"), Authorize(Policies.Staff)] public Task Delete(int id) => drives.DeleteAsync(id);

    [HttpGet("{id:int}/candidates"), Authorize(Policies.Staff)] public Task<List<CandidateDto>> Candidates(int id) => drives.CandidatesAsync(id);
    [HttpGet("{id:int}/candidates/export"), Authorize(Policies.Staff)]
    public async Task<IActionResult> Export(int id) => File(await drives.ExportCandidatesAsync(id), Xlsx, $"drive-{id}-candidates.xlsx");
    [HttpPost("{id:int}/stage"), Authorize(Policies.Staff)] public async Task<CountDto> Stage(int id, StageUpdateRequest req) => new(await drives.UpdateStageAsync(id, req, User.Id()));

    [HttpPost("{id:int}/import"), Authorize(Policies.Staff), RequestSizeLimit(TabularFile.MaxBytes + 100_000)]
    public Task<ImportResultDto> Import(int id, IFormFile? file, [FromQuery] bool commit, [FromQuery] bool addMissing, [FromQuery] bool notify = true) =>
        imports.ImportAsync(id, file, commit, addMissing, notify, User.Id());
    [HttpGet("{id:int}/import/template"), Authorize(Policies.Staff)]
    public async Task<IActionResult> Template(int id) => File(await imports.TemplateAsync(id), Xlsx, $"drive-{id}-results.xlsx");

    [HttpGet("{id:int}/assurance"), Authorize(Policies.Staff)] public Task<AssuranceDto> Assurance(int id) => drives.AssuranceAsync(id);
    [HttpPost("{id:int}/remind"), Authorize(Policies.Staff)] public async Task<CountDto> Remind(int id) => new(await drives.RemindAsync(id));
}
