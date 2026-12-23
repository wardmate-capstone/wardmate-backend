using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using WardMate.Services.ApplicationWorkflow.Application;

namespace WardMate.Services.ApplicationWorkflow.Infrastructure;

public sealed class WorkflowDirectory(HttpClient http) : IWorkflowDirectory
{
    public async Task<WorkflowAccess?> Access(string token, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/v1/users/access-context");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<WorkflowAccess>(cancellationToken: ct)
            ?? throw new HttpRequestException("IAM trả ngữ cảnh rỗng.");
    }
    // includeInactive: phường ngừng nhận vẫn cần tên và trạng thái; danh sách mặc định của IAM chỉ còn phường ACTIVE.
    private async Task<WardReference?> Ward(string code, CancellationToken ct)
    {
        var wards = await http.GetFromJsonAsync<WardReference[]>("api/v1/wards?includeInactive=true", ct)
            ?? throw new HttpRequestException("IAM trả danh sách phường rỗng.");
        return wards.FirstOrDefault(w => w.Code == code);
    }
    // IAM bản cũ chưa trả status: coi là ACTIVE để thứ tự deploy không làm gián đoạn nộp hồ sơ.
    public async Task<string?> WardStatus(string code, CancellationToken ct) => await Ward(code, ct) is { } ward ? ward.Status ?? WardAcceptance.Active : null;
    public async Task<string?> WardName(string code, CancellationToken ct) => (await Ward(code, ct))?.Name;
    public async Task<OfficerTarget?> Officer(Guid id, string token, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/v1/manager/officers/{id}/assignment-context");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<OfficerTarget>(cancellationToken: ct)
            ?? throw new HttpRequestException("IAM trả cán bộ rỗng.");
    }
    private sealed record WardReference(string Code, string? Name = null, string? Status = null);
}
