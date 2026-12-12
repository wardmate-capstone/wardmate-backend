using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WardMate.RuntimeSettings;
using WardMate.Services.AnalyticsSystem.Application;

namespace WardMate.Services.AnalyticsSystem.API.Controllers;

// SYS-SETTINGS-01: các service đọc giá trị IT_ADMIN đã đặt. Không qua gateway; chỉ nhận khóa dịch vụ Analytics:ServiceKey.
[ApiController, AllowAnonymous, ApiExplorerSettings(IgnoreApi = true), Route("internal/v1/system/settings")]
public sealed class RuntimeSettingsController(ISystemAdministration service, IConfiguration config) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Values(CancellationToken ct)
    {
        var key = config["Analytics:ServiceKey"] ?? "";
        var supplied = Request.Headers["X-Analytics-Key"].ToString();
        if (Encoding.UTF8.GetByteCount(key) < 32 || !CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(key)), SHA256.HashData(Encoding.UTF8.GetBytes(supplied))))
            return Problem(statusCode: 401, title: "Không có quyền đọc cấu hình hệ thống.");
        return Ok((await service.OverriddenValues(ct)).Select(x => new RuntimeSettingValue(x.Key, x.Value)).ToArray());
    }
}
