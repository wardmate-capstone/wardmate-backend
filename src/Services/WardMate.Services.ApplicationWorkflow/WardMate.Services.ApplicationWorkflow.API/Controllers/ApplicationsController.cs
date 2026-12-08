using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WardMate.Services.ApplicationWorkflow.Application;

namespace WardMate.Services.ApplicationWorkflow.API.Controllers;

[ApiController, Authorize, Route("api/v1/applications")]
[ProducesResponseType<ProblemDetails>(400)]
[ProducesResponseType<ProblemDetails>(401)]
[ProducesResponseType<ProblemDetails>(404)]
[ProducesResponseType<ProblemDetails>(409)]
public sealed class ApplicationsController(ISender sender, IDocumentContentsClient documents) : ControllerBase
{
    private Guid Actor => Guid.Parse(User.FindFirstValue("sub")!);

    [HttpPost("{id:guid}/cancel"), Authorize(Policy = "workflow.cancel"), ProducesResponseType<ApplicationDto>(200)]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct) => Respond(await sender.Send(new CancelApplicationCommand(Actor, id), ct));

    [HttpPost, RequestSizeLimit(128 * 1024)]
    [ProducesResponseType<ApplicationDto>(201)]
    [Authorize(Policy = "workflow.create")]
    public async Task<IActionResult> Create(CreateApplicationInput input, CancellationToken ct)
    {
        var result = await sender.Send(new CreateApplicationCommand(Actor, input), ct);
        return result.Error is null ? CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value) : Respond(result);
    }

    [HttpGet]
    [ProducesResponseType<ApplicationPage>(200)]
    [Authorize(Policy = "workflow.read")]
    public async Task<IActionResult> List([FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(await sender.Send(new ListApplicationsQuery(Actor, page, pageSize), ct));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType<ApplicationDto>(200)]
    [AllowAnonymous]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            return Redirect($"/api/v1/public/qr-lookup?applicationId={id}");
        }

        Response.Headers.CacheControl = "no-store";
        return Respond(await sender.Send(new GetApplicationQuery(Actor, id), ct));
    }

    [HttpPatch("{id:guid}/checklists/{checklistId:guid}"), RequestSizeLimit(128 * 1024)]
    [ProducesResponseType<ApplicationDto>(200)]
    [Authorize(Policy = "workflow.checklist.write")]
    public async Task<IActionResult> UpdateChecklist(Guid id, Guid checklistId, UpdateChecklistInput input, CancellationToken ct)
    {
        var application = await sender.Send(new GetApplicationQuery(Actor, id), ct);
        if (application.Error is not null) return Respond(application);
        if (input.Status == "COMPLETED" && application.Value!.Checklists.Any(x => x.Id == checklistId))
        {
            var error = await documents.Validate(id, application.Value!.Checklists.Where(x => x.Id == checklistId), ct);
            if (error is not null) return error;
        }
        return Respond(await sender.Send(new UpdateChecklistCommand(Actor, id, checklistId, input), ct));
    }

    [HttpPost("{id:guid}/submit")]
    [ProducesResponseType<ApplicationDto>(200)]
    [ProducesResponseType<ProblemDetails>(422)]
    [Authorize(Policy = "workflow.submit")]
    public async Task<IActionResult> Submit(Guid id, CancellationToken ct)
    {
        var application = await sender.Send(new GetApplicationQuery(Actor, id), ct);
        if (application.Error is not null) return Respond(application);
        var error = await documents.Validate(id, application.Value!.Checklists
            .Where(x => x.IsRequired || x.Status == "COMPLETED"), ct);
        if (error is not null) return error;
        // DOC-FILEVER-01: chụp tệp cho lần gửi sắp tạo (không chặn nộp nếu DocumentForm lỗi).
        await documents.CaptureFiles(id, application.Value.CurrentVersionNumber + 1, ct);
        return Respond(await sender.Send(new SubmitApplicationCommand(Actor, id, User.FindFirstValue("officer_name")), ct));
    }

    private IActionResult Respond(WorkflowResult<ApplicationDto> result)
    {
        if (result.Error is null) return Ok(result.Value);
        var error = result.Error;
        var problem = new ProblemDetails { Status = error.Status, Title = error.Message, Instance = Request.Path,
            Extensions = { ["code"] = error.Code, ["traceId"] = HttpContext.TraceIdentifier } };
        if (error.Details is not null) problem.Extensions["missingItems"] = error.Details;
        return new ObjectResult(problem) { StatusCode = error.Status, ContentTypes = { "application/problem+json" } };
    }
}

