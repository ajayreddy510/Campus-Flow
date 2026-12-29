using CampusFlow.Api.Core;
using CampusFlow.Api.Services;
using CampusFlow.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CampusFlow.Api.Controllers;

/// <summary>An offer is identified by the candidate's registration, since each has at most one.</summary>
[ApiController, Route("api/v1/offers"), Authorize]
public class OffersController(OfferService offers) : ControllerBase
{
    [HttpGet("drive/{driveId:int}"), Authorize(Policies.Staff)] public Task<List<OfferCandidateDto>> ForDrive(int driveId) => offers.ForDriveAsync(driveId);
    [HttpPost("drive/{driveId:int}"), Authorize(Policies.Staff)] public async Task<CountDto> Issue(int driveId, IssueOffersRequest req) => new(await offers.IssueAsync(driveId, req));
    [HttpPost("drive/{driveId:int}/remind"), Authorize(Policies.Staff)] public async Task<CountDto> Remind(int driveId) => new(await offers.RemindAsync(driveId));
    [HttpGet("drive/{driveId:int}/export"), Authorize(Policies.Staff)]
    public async Task<IActionResult> Export(int driveId) => File(await offers.ExportAsync(driveId), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"drive-{driveId}-offers.xlsx");

    [HttpPut("{id:int}"), Authorize(Policies.Staff)] public Task Update(int id, OfferForm form) => offers.UpdateAsync(id, form);
    [HttpPost("{id:int}/withdraw"), Authorize(Policies.Staff)] public Task Withdraw(int id) => offers.WithdrawAsync(id);
    [HttpPost("{id:int}/letter"), Authorize(Policies.Staff), RequestSizeLimit(PdfFile.RequestLimit)] public Task SaveLetter(int id, IFormFile? file) => offers.SaveLetterAsync(id, file);
    [HttpDelete("{id:int}/letter"), Authorize(Policies.Staff)] public Task DeleteLetter(int id) => offers.DeleteLetterAsync(id);

    [HttpGet("mine"), Authorize(Policies.Student)] public Task<List<MyOfferDto>> Mine() => offers.MineAsync(User.Id());
    [HttpPost("{id:int}/reply"), Authorize(Policies.Student)] public Task Reply(int id, OfferReply reply) => offers.ReplyAsync(id, User.Id(), reply);
    [HttpGet("{id:int}/letter")]
    public async Task<IActionResult> Letter(int id)
    {
        var (content, name) = await offers.LetterAsync(id, User.IsInRole(nameof(UserRole.Student)) ? User.Id() : null);
        return File(content, "application/pdf", name);
    }
}
