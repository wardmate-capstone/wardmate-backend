using System.Text.RegularExpressions;

namespace WardMate.Services.AIOCR.Application;

// AI-FORM-LINE-01: AI HỖ TRỢ người dân hiểu MỘT dòng của tờ khai đang điền trực tuyến, như cán bộ một cửa đứng cạnh chỉ từng dòng.
// AI không ghi vào tờ khai, không điền hộ, không lưu câu hỏi. Hội thoại theo dòng nằm ở trình duyệt; FE gửi lại mỗi lượt.
public sealed record FormLineTurn(string Role, string Content);
public sealed record FormLineAssistInput(Guid ApplicationId, Guid ChecklistId, Guid TemplateId, string? LineKey, string LineText,
    FormLineTurn[]? Conversation, string? Question);

public sealed record TemplateLine(int Index, string? ParaId, string Text);

/// <summary>Thông tin hồ sơ/mẫu đã kiểm quyền; TemplateBytes là phôi mẫu gốc (không phải tờ khai người dân đã điền).</summary>
public sealed record FormLineTarget(Guid ProcedureId, string ProcedureTitle, string? CaseCode, string? CaseName,
    string ChecklistTitle, string TemplateName, byte[] TemplateBytes);

/// <summary>Ngữ cảnh gửi cho AI. LineText là dòng mẫu khi khớp; khi không khớp là chữ người dân gửi (dữ liệu không tin cậy).</summary>
public sealed record FormLineContext(string ProcedureTitle, string? CaseName, string TemplateName, string ChecklistTitle,
    string LineText, bool Matched, string? Section, string[] Before, string[] After);

public sealed record FormLineModelReply(string Answer, string[] HowToWrite, string? Example, string[] CommonMistakes,
    string[] LookAt, string? AskOfficerWhen, string[] SuggestedQuestions);

public sealed record FormLineAssistResult(string LineText, bool MatchedTemplateLine, string Answer, string[] HowToWrite, string? Example,
    string[] CommonMistakes, string[] LookAt, string? AskOfficerWhen, string[] SuggestedQuestions, ChatCitation[] Citations,
    bool Grounded, string Disclaimer, bool Cached = false);

public interface IFormLineSource
{
    // Kiểm bằng token người dân: chủ hồ sơ, DRAFT/NEED_REVISION, mục thuộc hồ sơ, mẫu thuộc mục; rồi tải phôi mẫu công khai.
    Task<FormLineTarget> Load(Guid applicationId, Guid citizenId, Guid checklistId, Guid templateId, string bearer, CancellationToken ct);
}

public interface IFormLineAssistant
{
    Task<(FormLineModelReply Reply, string Model)> AssistLine(FormLineContext context, IReadOnlyList<FormLineTurn> conversation, string? question,
        IReadOnlyList<KnowledgeHit> sources, CancellationToken ct);
}

public interface IFormLineAssistService
{
    Task<FormLineAssistResult> Assist(Guid citizenId, FormLineAssistInput input, string bearer, CancellationToken ct);
}

public static partial class FormLineAssist
{
    public const string Disclaimer = "Gợi ý do AI tạo ra chỉ mang tính hỗ trợ cho dòng bạn hỏi. Bạn tự quyết định nội dung điền và chịu trách nhiệm về thông tin khai.";
    public const string FirstQuestion = "Dòng này hỏi gì và tôi cần ghi gì vào đây?";
    public const int MaxLineText = 500, MaxQuestion = 1000, MaxTurns = 6, MaxUserTurn = 1000, MaxAssistantTurn = 3000;

    /// <summary>Kiểm đầu vào; trả bản đã cắt khoảng trắng. Câu hỏi null = lần bấm đầu, khi đó không được có hội thoại.</summary>
    public static FormLineAssistInput Validate(FormLineAssistInput input)
    {
        static AiFailure Bad(string message) => new(400, "ai.invalid_input", message);
        if (input.ApplicationId == Guid.Empty || input.ChecklistId == Guid.Empty || input.TemplateId == Guid.Empty)
            throw Bad("Cần applicationId, checklistId và templateId hợp lệ.");
        var line = input.LineText?.Trim() ?? "";
        if (line.Length is 0 or > MaxLineText) throw Bad($"Dòng cần hỏi phải có chữ và không quá {MaxLineText} ký tự.");
        var key = string.IsNullOrWhiteSpace(input.LineKey) ? null : input.LineKey.Trim();
        if (key is not null && !ParaId().IsMatch(key)) throw Bad("lineKey phải là mã đoạn (paraId) dạng thập lục phân.");
        var question = string.IsNullOrWhiteSpace(input.Question) ? null : input.Question.Trim();
        if (question?.Length > MaxQuestion) throw Bad($"Câu hỏi không quá {MaxQuestion} ký tự.");
        var turns = input.Conversation ?? [];
        if (turns.Length > MaxTurns) throw Bad($"Chỉ gửi tối đa {MaxTurns} lượt hỏi trước của dòng này.");
        if (question is null && turns.Length > 0) throw Bad("Hỏi tiếp thì cần nội dung câu hỏi.");
        var cleaned = turns.Select(t =>
        {
            if (t is null || t.Role is not ("user" or "assistant")) throw Bad("Mỗi lượt hỏi trước cần role là user hoặc assistant.");
            var content = t.Content?.Trim() ?? "";
            if (content.Length == 0 || content.Length > (t.Role == "user" ? MaxUserTurn : MaxAssistantTurn)) throw Bad("Nội dung lượt hỏi trước rỗng hoặc quá dài.");
            return new FormLineTurn(t.Role, content);
        }).ToArray();
        return input with { LineText = line, LineKey = key, Question = question, Conversation = cleaned };
    }

    [GeneratedRegex("^[0-9A-Fa-f]{1,16}$")]
    private static partial Regex ParaId();
}
