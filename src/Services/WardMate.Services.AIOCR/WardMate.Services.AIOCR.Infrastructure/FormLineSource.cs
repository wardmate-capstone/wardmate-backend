using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using WardMate.Services.AIOCR.Application;

namespace WardMate.Services.AIOCR.Infrastructure;

// AI-FORM-LINE-01: kiểm hồ sơ bằng token người dân (Workflow chỉ trả hồ sơ cho chủ), rồi tải phôi mẫu qua API công khai
// của DocumentForm (chỉ mẫu đang hoạt động). Không đọc tờ khai người dân đã điền.
public sealed class FormLineSource(HttpClient http, IConfiguration config) : IFormLineSource
{
    public async Task<FormLineTarget> Load(Guid applicationId, Guid citizenId, Guid checklistId, Guid templateId, string bearer, CancellationToken ct)
    {
        var workflow = Root("Services:ApplicationWorkflow:BaseUrl", "ai.workflow_not_configured", "Chưa cấu hình ApplicationWorkflow.");
        var documents = Root("Services:DocumentForm:BaseUrl", "ai.document_service_not_configured", "Chưa cấu hình DocumentForm.");
        using var request = new HttpRequestMessage(HttpMethod.Get, Url(workflow, $"api/v1/applications/{applicationId}"));
        request.Headers.Authorization = AuthenticationHeaderValue.Parse(bearer);
        using var response = await http.SendAsync(request, ct);
        Check(response);
        var application = await response.Content.ReadFromJsonAsync<WorkflowApplication>(cancellationToken: ct);
        if (application is null || application.Id != applicationId || application.Checklists is null)
            throw new AiFailure(503, "ai.checklist_source_invalid", "Workflow trả dữ liệu hồ sơ không hợp lệ.");
        if (application.UserId != citizenId)
            throw new AiFailure(403, "ai.not_application_owner", "Chỉ người nộp hồ sơ mới dùng được AI hỗ trợ điền tờ khai này.");
        if (!CitizenAssist.CitizenEditable(application.Status)) throw CitizenAssist.NotEditable();
        var item = application.Checklists.SingleOrDefault(c => c.Id == checklistId)
            ?? throw new AiFailure(404, "ai.checklist_not_found", "Không tìm thấy mục giấy tờ này trong hồ sơ.");
        var form = (item.Forms ?? []).FirstOrDefault(f => f.FormTemplateId == templateId);
        if (form is null && item.FormTemplateId != templateId)
            throw new AiFailure(404, "ai.template_not_in_checklist", "Mẫu tờ khai không thuộc mục giấy tờ này.");

        using var download = new HttpRequestMessage(HttpMethod.Get, Url(documents, $"api/v1/public/form-templates/{templateId}/download-docx"));
        using var file = await http.SendAsync(download, HttpCompletionOption.ResponseHeadersRead, ct);
        if (file.StatusCode == HttpStatusCode.NotFound)
            throw new AiFailure(404, "ai.template_not_found", "Mẫu tờ khai không còn được sử dụng.");
        if (!file.IsSuccessStatusCode) throw new AiFailure(503, "ai.document_access_failed", "Không tải được mẫu tờ khai.");
        if (file.Content.Headers.ContentLength > 8 * 1024 * 1024) throw new AiFailure(413, "ai.file_too_large", "Mẫu tờ khai lớn hơn 8 MiB.");
        await using var stream = await file.Content.ReadAsStreamAsync(ct);
        var bytes = await GeminiAssistant.ReadBounded(stream, ct);
        var title = item.Title?.Trim() ?? "";
        var templateName = form?.FormName?.Trim() is { Length: > 0 } name ? name : title;
        return new(application.ProcedureId, application.ProcedureTitle ?? "", application.CaseCode, application.CaseName, title, templateName, bytes);
    }

    private static string Url(Uri root, string path) => root.AbsoluteUri.TrimEnd('/') + "/" + path;

    private Uri Root(string key, string code, string message) =>
        Uri.TryCreate(config[key], UriKind.Absolute, out var root) && root.Scheme is "https" or "http"
            && root.UserInfo.Length == 0 && root.Query.Length == 0 && root.Fragment.Length == 0
            ? root : throw new AiFailure(503, code, message);

    private static void Check(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode) return;
        var status = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => 401, HttpStatusCode.Forbidden => 403, HttpStatusCode.NotFound => 404, _ => 503
        };
        throw new AiFailure(status, "ai.document_access_failed", "Không lấy được hồ sơ theo quyền của người đăng nhập.");
    }

    private sealed record WorkflowApplication(Guid Id, Guid UserId, string Status, Guid ProcedureId, string? ProcedureTitle,
        string? CaseCode, string? CaseName, ChecklistItem[]? Checklists);
    private sealed record ChecklistItem(Guid Id, string? Title, Guid? FormTemplateId, ChecklistForm[]? Forms);
    private sealed record ChecklistForm(string? FormName, Guid? FormTemplateId);
}
