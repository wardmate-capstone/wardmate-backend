using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WardMate.Services.ApplicationWorkflow.Application;

namespace WardMate.Services.ApplicationWorkflow.API.Controllers;

[Route("api/v1/staffing/leave-quotas")]
public sealed class LeaveQuotasController(ILeaveQuotaService service) : ReviewControllerBase
{
    private CalendarActor CalendarUser => new(
        Guid.Parse(User.FindFirstValue("sub")!),
        User.FindFirstValue("ward_code"),
        (User.IsInRole("MANAGER") || User.IsInRole("FRONT_DESK_OFFICER")) && User.HasClaim("permissions", "workflow.staffing.read"),
        User.IsInRole("MANAGER") && User.HasClaim("permissions", "workflow.staffing.manage"),
        User.IsInRole("IT_ADMIN") && User.HasClaim("permissions", "workflow.calendar.manage"),
        User.FindFirstValue("officer_name"));

    private async Task<IActionResult> Safe<T>(Func<Task<WorkflowResult<T>>> action)
    {
        try { return Respond(await action()); }
        catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException || e is OperationCanceledException && !HttpContext.RequestAborted.IsCancellationRequested)
        { return Respond(WorkflowResult<T>.Fail(503, "staffing.iam_unavailable", "Chưa xác minh được cán bộ từ IAM.")); }
    }

    [HttpGet("global"), Authorize(Policy = "workflow.calendar.manage")]
    public Task<IActionResult> GetGlobal([FromQuery] int year, CancellationToken ct) =>
        Safe(() => service.GetGlobal(CalendarUser, year, ct));

    [HttpPut("global"), Authorize(Policy = "workflow.calendar.manage")]
    public Task<IActionResult> SetGlobal(GlobalLeaveQuotaInput input, CancellationToken ct) =>
        Safe(() => service.SetGlobal(CalendarUser, input, ct));

    [HttpGet("ward"), Authorize(Policy = "workflow.staffing.manage")]
    public Task<IActionResult> GetWard([FromQuery] int year, [FromQuery] int? month = null, CancellationToken ct = default)
    {
        var auth = Request.Headers.Authorization.ToString();
        var token = auth.Length > 7 ? auth[7..] : "";
        return Safe(() => service.GetWard(Actor, year, month, token, ct));
    }

    [HttpPut("ward"), Authorize(Policy = "workflow.staffing.manage")]
    public Task<IActionResult> SetWard(WardLeaveQuotaInput input, CancellationToken ct) =>
        Safe(() => service.SetWard(Actor, input, ct));

    [HttpGet("my"), Authorize(Policy = "workflow.staffing.read")]
    public Task<IActionResult> My([FromQuery] int? year = null, [FromQuery] int? month = null, CancellationToken ct = default) =>
        Safe(() => service.GetMyQuota(Actor, year, month, ct));
}
