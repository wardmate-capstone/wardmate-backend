using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WardMate.Services.ApplicationWorkflow.Application;

namespace WardMate.Services.ApplicationWorkflow.API.Controllers;

[Route("api/v1/manager/applications"), Authorize(Policy = "workflow.dispatch.read")]
public sealed class ManagerDispatchController(IDispatchService dispatch, Microsoft.Extensions.Options.IOptions<StaffingOptions> staffingOptions) : ReviewControllerBase
{
    private string Token => Request.Headers.Authorization.ToString()["Bearer ".Length..];
    private async Task<IActionResult> Safe<T>(Func<Task<WorkflowResult<T>>> action)
    {
        try { return Respond(await action()); }
        catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException || e is OperationCanceledException && !HttpContext.RequestAborted.IsCancellationRequested)
        { return Respond(WorkflowResult<T>.Fail(503, "dispatch.dependency_unavailable", "Chưa xác minh được dữ liệu IAM/Catalog. Vui lòng thử lại.")); }
    }
    [HttpGet]
    public Task<IActionResult> List(CancellationToken ct, [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null, [FromQuery] string? sort = null, [FromQuery] string? status = null) =>
        Safe(() => dispatch.List(Actor, new DispatchListQuery(page, pageSize, search, sort, status), ct));
    [HttpGet("{id:guid}/assignment-candidates")]
    public Task<IActionResult> Candidates(Guid id, CancellationToken ct)
    {
        if (staffingOptions.Value.SkipShiftCheck)
            Response.Headers["X-Staffing-Shift-Check"] = "skipped";
        return Safe(() => dispatch.Candidates(Actor, id, Token, ct));
    }
    // WF-ASSIGN-STRANDED-01: hồ sơ đang gắn cán bộ không còn xử lý được (khóa, rời phường, mất vai trò/lĩnh vực, đang nghỉ).
    [HttpGet("stranded")]
    public Task<IActionResult> Stranded(CancellationToken ct) => Safe(() => dispatch.Stranded(Actor, Token, ct));
    [HttpPost("stranded/release"), Authorize(Policy = "workflow.dispatch.write"), RequestSizeLimit(16384)]
    public Task<IActionResult> ReleaseStranded(StrandedReleaseInput input, CancellationToken ct) => Safe(() => dispatch.ReleaseStranded(Actor, input, Token, ct));
    [HttpGet("{id:guid}/assignments")]
    public Task<IActionResult> History(Guid id, CancellationToken ct) => Safe(() => dispatch.History(Actor, id, ct));
    [HttpPost("{id:guid}/assignments"), Authorize(Policy = "workflow.dispatch.write"), RequestSizeLimit(16384)]
    public Task<IActionResult> Assign(Guid id, DispatchAssignmentInput input, CancellationToken ct) => Safe(() => dispatch.Assign(Actor, id, input, Token, ct));
}
