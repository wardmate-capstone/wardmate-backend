using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WardMate.Services.ApplicationWorkflow.Application;

namespace WardMate.Services.ApplicationWorkflow.API.Controllers;

[Route("api/v1/staffing"), Authorize(Policy = "workflow.staffing.read")]
public sealed class StaffingController(IStaffingService service) : ReviewControllerBase
{
    private async Task<IActionResult> Safe<T>(Func<Task<WorkflowResult<T>>> action)
    {
        try { return Respond(await action()); }
        catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException || e is OperationCanceledException && !HttpContext.RequestAborted.IsCancellationRequested)
        { return Respond(WorkflowResult<T>.Fail(503, "staffing.iam_unavailable", "Chưa xác minh được cán bộ từ IAM.")); }
    }
    [HttpGet("shifts")]
    public Task<IActionResult> Shifts([FromQuery] DateTimeOffset from, [FromQuery] DateTimeOffset to, CancellationToken ct) => Safe(() => service.Shifts(Actor, from, to, ct));
    [HttpGet("ward-shifts"), Authorize(Policy = "workflow.staffing.manage"), ProducesResponseType<WardShiftView[]>(200)]
    public Task<IActionResult> WardShifts([FromQuery] int year, [FromQuery] int month, CancellationToken ct) => Safe(() => service.WardShifts(Actor, year, month, ct));
    [HttpPost("shifts"), Authorize(Policy = "workflow.staffing.manage")]
    public Task<IActionResult> Create(ShiftInput input, CancellationToken ct) => Safe(() => service.CreateShift(Actor, input, Request.Headers.Authorization.ToString()[7..], ct));
    [HttpPost("shifts/{id:guid}/cancel"), Authorize(Policy = "workflow.staffing.manage")]
    public Task<IActionResult> Cancel(Guid id, StaffingReason input, CancellationToken ct) => Safe(() => service.CancelShift(Actor, id, input, ct));
    [HttpGet("leaves")]
    public Task<IActionResult> Leaves([FromQuery] DateTimeOffset from, [FromQuery] DateTimeOffset to, CancellationToken ct) => Safe(() => service.Leaves(Actor, from, to, ct));
    [HttpGet("leaves/statistics"), ProducesResponseType<LeaveStatisticsView>(200)]
    public Task<IActionResult> LeaveStatistics([FromQuery] int year, [FromQuery] int? month, [FromQuery] Guid? officerId, CancellationToken ct)
    {
        var auth = Request.Headers.Authorization.ToString();
        var token = auth.Length > 7 ? auth[7..] : "";
        return Safe(() => service.LeaveStatistics(Actor, year, month, officerId, token, ct));
    }
    [HttpPost("leaves"), Authorize(Policy = "workflow.leave.request")]
    public Task<IActionResult> RequestLeave(LeaveInput input, CancellationToken ct) => Safe(() => service.RequestLeave(Actor, input, ct));
    [HttpGet("leaves/{id:guid}"), ProducesResponseType<LeaveDetailView>(200)]
    public Task<IActionResult> LeaveDetail(Guid id, CancellationToken ct) => Safe(() => service.LeaveDetail(Actor, id, ct));
    [HttpGet("leaves/{id:guid}/shift-impact"), Authorize(Policy = "workflow.staffing.manage"), ProducesResponseType<LeaveShiftImpact[]>(200)]
    public Task<IActionResult> ShiftImpact(Guid id, CancellationToken ct) => Safe(() => service.ShiftImpact(Actor, id, ct));
    [HttpPost("leaves/{id:guid}/decision"), Authorize(Policy = "workflow.staffing.decide")]
    public Task<IActionResult> Decide(Guid id, LeaveDecisionInput input, CancellationToken ct) => Safe(() => service.DecideLeave(Actor, id, input, ct));
    [HttpGet("leaves/{id:guid}/impact"), Authorize(Policy = "workflow.staffing.manage")]
    public Task<IActionResult> Impact(Guid id, CancellationToken ct) => Safe(() => service.Impact(Actor, id, ct));
    [HttpGet("leaves/{id:guid}/history")]
    public Task<IActionResult> History(Guid id, CancellationToken ct) => Safe(() => service.LeaveHistory(Actor, id, ct));
}
