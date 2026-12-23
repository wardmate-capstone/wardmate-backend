using System.Net.Http.Json;
using System.Text;
using Microsoft.Extensions.Configuration;
using WardMate.Services.IAM.Application.Accounts;

namespace WardMate.Services.IAM.Infrastructure.Persistence;

/// <summary>WARD-LIFECYCLE-01: hỏi ApplicationWorkflow số hồ sơ còn lại của phường qua API nội bộ, không đọc DB Workflow.</summary>
public sealed class WardApplicationCounter(HttpClient http, IConfiguration config) : IWardApplicationCounter
{
    public async Task<WardApplicationCounts> Count(string wardCode, CancellationToken ct)
    {
        var key = config["Analytics:ServiceKey"] ?? "";
        if (!Uri.TryCreate(config["Workflow:BaseUrl"], UriKind.Absolute, out var root) || root.Scheme is not ("http" or "https")
            || !string.IsNullOrEmpty(root.UserInfo) || Encoding.UTF8.GetByteCount(key) < 32)
            throw new HttpRequestException("Workflow:BaseUrl or Analytics:ServiceKey is not configured.");
        using var request = new HttpRequestMessage(HttpMethod.Get,
            new Uri($"{root.AbsoluteUri.TrimEnd('/')}/internal/wards/{Uri.EscapeDataString(wardCode)}/application-counts"));
        request.Headers.Add("X-Analytics-Key", key);
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        // Thiếu trường phải coi là lỗi, không được hiểu thành 0 hồ sơ.
        var body = await response.Content.ReadFromJsonAsync<Payload>(cancellationToken: ct);
        return body is { OpenApplicationCount: { } open and >= 0, DocumentsReadyCount: { } ready and >= 0 }
            ? new(open, ready) : throw new HttpRequestException("Invalid ward application counts.");
    }
    private sealed record Payload(int? OpenApplicationCount, int? DocumentsReadyCount);
}
