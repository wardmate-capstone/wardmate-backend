using System.Security.Cryptography;
using WardMate.Services.AIOCR.Application;
using WardMate.Services.AIOCR.Infrastructure.Knowledge;

namespace WardMate.Services.AIOCR.Infrastructure;

// AI-FORM-LINE-01: ghép kiểm quyền, tìm dòng trong phôi mẫu, nguồn kiến thức (nếu bật RAG) và gọi AI.
// Lần bấm đầu của một dòng mẫu đã khớp không chứa dữ liệu người dân nên dùng chung cache 7 ngày cho mọi người.
public sealed class FormLineAssistService(IFormLineSource source, IFormLineAssistant assistant, IKnowledgeRetriever retriever,
    KnowledgeSettings knowledge, AssistResultCache cache) : IFormLineAssistService
{
    public static readonly TimeSpan FirstAnswerTtl = TimeSpan.FromDays(7);
    public const int MaxSources = 5;

    public async Task<FormLineAssistResult> Assist(Guid citizenId, FormLineAssistInput raw, string bearer, CancellationToken ct)
    {
        var input = FormLineAssist.Validate(raw);
        var target = await source.Load(input.ApplicationId, citizenId, input.ChecklistId, input.TemplateId, bearer, ct);
        var lines = FormTemplateLines.Extract(target.TemplateBytes)
            ?? throw new AiFailure(422, "ai.template_unreadable", "Không đọc được nội dung mẫu tờ khai.");
        var index = FormTemplateLines.Match(lines, input.LineKey, input.LineText);
        var context = index is int i
            ? Context(target, lines[i].Text, true, FormTemplateLines.Around(lines, i))
            : Context(target, input.LineText, false, (null, [], []));

        string? key = null;
        if (index is int matched && input.Question is null)
        {
            key = "line|" + input.TemplateId + "|" + Convert.ToHexString(SHA256.HashData(target.TemplateBytes)) + "|" + matched + "|"
                + target.ProcedureId + "|" + target.CaseCode + "|" + knowledge.RagEnabled;
            if (cache.TryGet<FormLineAssistResult>(key, out var hit)) return hit with { LineText = input.LineText, Cached = true };
        }

        KnowledgeHit[] sources = [];
        if (knowledge.RagEnabled)
        {
            var query = string.Join(' ', new[] { target.ProcedureTitle, target.CaseName, FormTemplateLines.Label(context.LineText), input.Question }
                .Where(x => !string.IsNullOrWhiteSpace(x)));
            sources = Relevant(await retriever.Search(query.Length > 1000 ? query[..1000] : query, knowledge.TopK, ct), target.ProcedureId);
        }
        var (reply, _) = await assistant.AssistLine(context, input.Conversation ?? [], input.Question, sources, ct);
        var citations = sources.Length == 0 ? null : ChatService.Cite(string.Join('\n', new[] { reply.Answer, reply.Example, reply.AskOfficerWhen }
            .Concat(reply.HowToWrite).Concat(reply.CommonMistakes).Concat(reply.LookAt).Where(x => x is not null)), sources);
        var result = new FormLineAssistResult(input.LineText, index is not null, reply.Answer, reply.HowToWrite, reply.Example, reply.CommonMistakes,
            reply.LookAt, reply.AskOfficerWhen, reply.SuggestedQuestions, citations ?? [], citations is not null, FormLineAssist.Disclaimer);
        if (key is not null) cache.Set(key, result, FirstAnswerTtl);
        return result;
    }

    /// <summary>Ưu tiên nguồn của đúng thủ tục; nguồn chung (không gắn thủ tục) dùng thêm; bỏ nguồn của thủ tục khác.</summary>
    public static KnowledgeHit[] Relevant(IEnumerable<KnowledgeHit> hits, Guid procedureId) => hits
        .Where(h => h.ProcedureId is null || h.ProcedureId == procedureId)
        .OrderByDescending(h => h.ProcedureId == procedureId).ThenByDescending(h => h.Score).Take(MaxSources).ToArray();

    private static FormLineContext Context(FormLineTarget t, string line, bool matched, (string? Section, string[] Before, string[] After) around) =>
        new(t.ProcedureTitle, t.CaseName, t.TemplateName, t.ChecklistTitle, line, matched, around.Section, around.Before, around.After);
}
