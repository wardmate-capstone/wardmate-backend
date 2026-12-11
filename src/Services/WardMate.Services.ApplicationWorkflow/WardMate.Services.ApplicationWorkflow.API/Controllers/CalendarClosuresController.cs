using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WardMate.Services.ApplicationWorkflow.Application;
namespace WardMate.Services.ApplicationWorkflow.API.Controllers;

[Route("api/v1/staffing/closures")]
public sealed class CalendarClosuresController(ICalendarClosureService service) : ReviewControllerBase
{
    private CalendarActor CalendarUser => new(Guid.Parse(User.FindFirstValue("sub")!),User.FindFirstValue("ward_code"),
        (User.IsInRole("MANAGER") || User.IsInRole("FRONT_DESK_OFFICER")) && User.HasClaim("permissions","workflow.staffing.read"),
        User.IsInRole("MANAGER") && User.HasClaim("permissions","workflow.staffing.manage"),
        User.IsInRole("IT_ADMIN") && User.HasClaim("permissions","workflow.calendar.manage"), User.FindFirstValue("officer_name"),
        User.IsInRole("REGISTERED_CITIZEN"));
    [HttpGet, Authorize(Policy="workflow.calendar.read")]
    public async Task<IActionResult> List([FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct) => Respond(await service.List(CalendarUser,from,to,ct));
    [HttpGet("yearly"), Authorize(Policy="workflow.calendar.yearly.read")]
    public async Task<IActionResult> Yearly([FromQuery] int year, [FromQuery] string? wardCode = null, [FromQuery] bool includeCancelled = false, CancellationToken ct = default) =>
        Respond(await service.ListByYear(CalendarUser, year, wardCode, includeCancelled, ct));
    [HttpGet("today"), Authorize(Policy="workflow.staffing.read")]
    public async Task<IActionResult> Today([FromQuery] bool notifyInApp = true, CancellationToken ct = default)
    {
        Response.Headers.CacheControl = "no-store";
        return Respond(await service.GetToday(CalendarUser, notifyInApp, ct));
    }
    [HttpGet("national/yearly/preview"), Authorize(Policy="workflow.calendar.manage")]
    public async Task<IActionResult> PreviewNationalYear([FromQuery] int year, [FromQuery] bool includeSubstituteDays = true, [FromQuery] bool nationalDayAdjacentBefore = false, CancellationToken ct = default) =>
        Respond(await service.PreviewNationalYear(CalendarUser, year, includeSubstituteDays, nationalDayAdjacentBefore, ct));
    [HttpPost("national/yearly"), Authorize(Policy="workflow.calendar.manage")]
    public async Task<IActionResult> SyncNationalYear(NationalYearSyncInput input, CancellationToken ct) =>
        Respond(await service.SyncNationalYear(CalendarUser, input, ct));
    [HttpPost, Authorize(Policy="workflow.staffing.manage")]
    public async Task<IActionResult> Create(ClosureInput input,CancellationToken ct) => Respond(await service.Create(CalendarUser,input,false,ct));
    [HttpPost("national"), Authorize(Policy="workflow.calendar.manage")]
    public async Task<IActionResult> National(ClosureInput input,CancellationToken ct) => Respond(await service.Create(CalendarUser,input,true,ct));
    [HttpPost("{id:guid}/cancel"), Authorize(Policy="workflow.calendar.cancel")]
    public async Task<IActionResult> Cancel(Guid id,ClosureCancelInput input,CancellationToken ct) => Respond(await service.Cancel(CalendarUser,id,input,ct));
}
