using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WardMate.Services.IAM.API.Authorization;
using WardMate.Services.IAM.API.Errors;
using WardMate.Services.IAM.Application.Accounts;
using WardMate.Services.IAM.Application.Common;

namespace WardMate.Services.IAM.API.Controllers;

/// <summary>WARD-LIFECYCLE-01: IT_ADMIN sửa tên, ngừng nhận hồ sơ mới, ngừng hoạt động và kích hoạt lại phường.</summary>
[ApiController, Route("api/v1/accounts/wards/{wardId:guid}")]
[Authorize(Policy = AccountManagementRequirement.Policy), Authorize(Policy = RbacAdministratorRequirement.Policy), Authorize(Policy = "iam.wards.manage")]
public sealed class WardAdministrationController(IWardAdministration wards) : ControllerBase
{
    private Guid ActorId => Guid.Parse(User.FindFirstValue("sub")!);
    private IActionResult Respond<T>(Result<T> result) => result.IsSuccess ? Ok(result.Value) : result.ToProblem(HttpContext);

    /// <summary>Code chỉ khai báo để từ chối rõ ràng khi client gửi kèm mã phường.</summary>
    public sealed record RenameWardInput(string? Name, JsonElement? Code = null);

    [HttpPut, RequestSizeLimit(4096), ProducesResponseType<WardDto>(200)]
    public async Task<IActionResult> Rename(Guid wardId, RenameWardInput input, CancellationToken ct) =>
        Respond(input.Code is not null ? Result<WardDto>.Failure(WardErrors.CodeImmutable) : await wards.Rename(ActorId, wardId, input.Name, ct));

    [HttpPost("stop-accepting"), ProducesResponseType<WardDto>(200)]
    public async Task<IActionResult> StopAccepting(Guid wardId, CancellationToken ct) => Respond(await wards.StopAccepting(ActorId, wardId, ct));

    /// <summary>Số cán bộ và hồ sơ còn lại, để cảnh báo trước khi bấm ngừng hoạt động.</summary>
    [HttpGet("deactivation-check"), ProducesResponseType<WardDeactivationCheckDto>(200)]
    public async Task<IActionResult> DeactivationCheck(Guid wardId, CancellationToken ct) => Respond(await wards.DeactivationCheck(ActorId, wardId, ct));

    [HttpPost("deactivate"), ProducesResponseType<WardDeactivatedDto>(200)]
    public async Task<IActionResult> Deactivate(Guid wardId, CancellationToken ct) => Respond(await wards.Deactivate(ActorId, wardId, ct));

    [HttpPost("reactivate"), ProducesResponseType<WardDto>(200)]
    public async Task<IActionResult> Reactivate(Guid wardId, CancellationToken ct) => Respond(await wards.Reactivate(ActorId, wardId, ct));
}
