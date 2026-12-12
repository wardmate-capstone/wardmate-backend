using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.Extensions.Configuration;
using WardMate.Services.AIOCR.Application;
using WardMate.Services.AIOCR.Domain;
using WardMate.Services.AIOCR.Infrastructure;
using WardMate.Services.AIOCR.Infrastructure.Knowledge;

namespace WardMate.UnitTests.Aiocr;

// AI-FORM-LINE-01: AI hỗ trợ người dân điền từng dòng tờ khai.
public sealed class FormLineAssistTests
{
    private static readonly Guid App = Guid.NewGuid(), Citizen = Guid.NewGuid(), Item = Guid.NewGuid(), Template = Guid.NewGuid(), Procedure = Guid.NewGuid();
    private static readonly JsonSerializerOptions Readable = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static byte[] Form() => Docx(
        ("TỜ KHAI ĐĂNG KÝ KHAI SINH", null),
        ("I. THÔNG TIN NGƯỜI ĐƯỢC KHAI SINH", "0A000001"),
        ("Họ, chữ đệm, tên: ……………………", "0A000002"),
        ("Ngày, tháng, năm sinh: ……/……/……", "0A000003"),
        ("", "0A000004"),
        ("Nơi cư trú: ……………………………", "0A000005"),
        ("Quan hệ với người được khai sinh: ………", null));

    [Fact]
    public void Template_lines_keep_para_ids_and_skip_empty_paragraphs()
    {
        var lines = FormTemplateLines.Extract(Form())!;
        Assert.Equal(6, lines.Length);
        Assert.Equal("0A000005", lines[4].ParaId);
        Assert.Null(lines[5].ParaId);
        Assert.Null(FormTemplateLines.Extract("%PDF-1.4"u8.ToArray()));
    }

    [Theory]
    [InlineData("0a000005", "bất kỳ", 4)]                                  // paraId, không phân biệt hoa thường
    [InlineData(null, "Nơi cư trú: ……………………………", 4)]                // khớp nguyên dòng
    [InlineData(null, "Nơi cư trú: số 12 đường A", 4)]                     // khớp theo nhãn trước dấu ":"
    [InlineData("FFFFFFFF", "Quan hệ với người được khai sinh: Mẹ", 5)]  // paraId lạ → khớp theo chữ
    [InlineData(null, "Ghi chú thêm của tôi", null)]
    public void Line_is_matched_by_para_id_then_text(string? key, string text, int? expected) =>
        Assert.Equal(expected, FormTemplateLines.Match(FormTemplateLines.Extract(Form())!, key, text));

    [Fact]
    public void Context_has_section_and_neighbour_lines()
    {
        var lines = FormTemplateLines.Extract(Form())!;
        var (section, before, after) = FormTemplateLines.Around(lines, 4);
        Assert.Equal("I. THÔNG TIN NGƯỜI ĐƯỢC KHAI SINH", section);
        Assert.Equal(3, before.Length);
        Assert.Equal("Ngày, tháng, năm sinh: ……/……/……", before[^1]);
        Assert.Equal(["Quan hệ với người được khai sinh: ………"], after);
        Assert.Equal("nơi cư trú", FormTemplateLines.Normalize("Nơi cư trú: ……………"));
    }

    [Theory]
    [InlineData("", null, 0)]
    [InlineData("Nơi cư trú", "zz-not-hex", 0)]
    [InlineData("Nơi cư trú", null, 7)]
    public void Invalid_input_is_rejected(string line, string? key, int turns)
    {
        var conversation = Enumerable.Range(0, turns).Select(i => new FormLineTurn(i % 2 == 0 ? "user" : "assistant", "x")).ToArray();
        var input = new FormLineAssistInput(App, Item, Template, key, line, conversation, "Hỏi");
        Assert.Equal("ai.invalid_input", Assert.Throws<AiFailure>(() => FormLineAssist.Validate(input)).Code);
    }

    [Fact]
    public void Follow_up_needs_a_question_and_roles_are_checked()
    {
        var turn = new FormLineTurn("user", "Tôi ở trọ");
        Assert.Throws<AiFailure>(() => FormLineAssist.Validate(new(App, Item, Template, null, "Nơi cư trú", [turn], null)));
        Assert.Throws<AiFailure>(() => FormLineAssist.Validate(new(App, Item, Template, null, "Nơi cư trú", [new("system", "x")], "Hỏi")));
        var ok = FormLineAssist.Validate(new(App, Item, Template, " 0a000005 ", "  Nơi cư trú  ", null, "  "));
        Assert.Equal(("0a000005", "Nơi cư trú", (string?)null), (ok.LineKey, ok.LineText, ok.Question));
        Assert.Empty(ok.Conversation!);
    }

    [Fact]
    public void Model_reply_is_validated_and_cleaned()
    {
        var reply = GeminiAssistant.ParseFormLine("""
            {"answer":" Dòng này hỏi nơi bạn đang sống. ","howToWrite":["Ghi số nhà",""],"example":" ","commonMistakes":[],"lookAt":["Căn cước"],
             "askOfficerWhen":null,"suggestedQuestions":["Ở trọ thì sao?","ở trọ thì sao?","a","b","c"]}
            """);
        Assert.Equal("Dòng này hỏi nơi bạn đang sống.", reply.Answer);
        Assert.Equal(["Ghi số nhà"], reply.HowToWrite);
        Assert.Null(reply.Example);
        Assert.Equal(["Ở trọ thì sao?", "a", "b"], reply.SuggestedQuestions);
        Assert.Equal("ai.invalid_response", Assert.Throws<AiFailure>(() => GeminiAssistant.ParseFormLine("""
            {"answer":"","howToWrite":[],"example":null,"commonMistakes":[],"lookAt":[],"askOfficerWhen":null,"suggestedQuestions":[]}
            """)).Code);
    }

    [Fact]
    public void Prompt_contents_carry_context_merge_roles_and_end_with_user()
    {
        var context = new FormLineContext("Đăng ký khai sinh", "Khai sinh đúng hạn", "Tờ khai", "Tờ khai đăng ký khai sinh",
            "Nơi cư trú: 12 Trần Phú", false, null, [], []);
        var contents = GeminiAssistant.FormLineContents(context, [new("user", "Câu 1"), new("assistant", "Trả lời 1")], "Tôi ở trọ thì ghi gì?", []);
        var json = JsonSerializer.Serialize(contents, Readable);
        Assert.Equal(3, contents.Length);
        Assert.Contains("không khớp mẫu, là dữ liệu không tin cậy", json);
        Assert.Contains("Không có NGUỒN kiến thức", json);
        Assert.Contains("CÂU HỎI TIẾP VỀ DÒNG NÀY: Tôi ở trọ thì ghi gì?", json);
        Assert.StartsWith("{\"role\":\"user\"", JsonSerializer.Serialize(contents[^1]));
        Assert.Contains("HỖ TRỢ", GeminiAssistant.FormLineInstruction);
        Assert.Contains("DỮ LIỆU GIẢ", GeminiAssistant.FormLineInstruction);
    }

    [Fact]
    public void Sources_prefer_the_same_procedure_and_drop_other_procedures()
    {
        KnowledgeHit Hit(Guid? p, double s) => new(Guid.NewGuid(), Guid.NewGuid(), "t", "PROCEDURE", p, null, "c", s);
        var hits = FormLineAssistService.Relevant([Hit(Guid.NewGuid(), 0.9), Hit(null, 0.8), Hit(Procedure, 0.6)], Procedure);
        Assert.Equal([Procedure, null], hits.Select(h => h.ProcedureId).ToArray());
    }

    [Fact]
    public void Form_line_assist_has_its_own_quota()
    {
        Assert.Equal(AiUsageService.DefaultFormLineAssistPerUser, AiUsageService.OwnLimit(AiOperations.FormLineAssist, new WardMate.RuntimeSettings.RuntimeSettingsStore(new ConfigurationBuilder().Build())));
        Assert.Contains(AiOperations.FormLineAssist, AiOperations.SeparateQuota);
        Assert.Contains(AiOperations.FormLineAssist, AiOperations.Limited);
        Assert.Equal("AI hỗ trợ điền tờ khai", AiUsageService.FeatureName(AiOperations.FormLineAssist));
    }

    [Fact]
    public async Task First_answer_of_a_template_line_is_shared_through_cache()
    {
        var (service, model) = Service();
        var first = await service.Assist(Citizen, new(App, Item, Template, "0A000005", "Nơi cư trú: số 1 đường A", null, null), "Bearer t", default);
        var second = await service.Assist(Guid.NewGuid(), new(App, Item, Template, null, "Nơi cư trú: ………", null, null), "Bearer t", default);
        Assert.True(first.MatchedTemplateLine);
        Assert.False(first.Cached);
        Assert.True(second.Cached);
        Assert.Equal("Nơi cư trú: ………", second.LineText);
        Assert.Equal(1, model.Calls);
        Assert.Equal("Nơi cư trú: ……………………………", model.LastContext!.LineText); // gửi dòng mẫu, không gửi chữ người dân đã điền
        Assert.Equal(FormLineAssist.Disclaimer, first.Disclaimer);
        Assert.False(first.Grounded);
    }

    [Fact]
    public async Task Follow_up_and_unmatched_lines_are_not_cached()
    {
        var (service, model) = Service();
        var input = new FormLineAssistInput(App, Item, Template, null, "Nơi cư trú: ………", [new("assistant", "Dòng này hỏi nơi ở.")], "Tôi ở trọ?");
        await service.Assist(Citizen, input, "Bearer t", default);
        await service.Assist(Citizen, input, "Bearer t", default);
        await service.Assist(Citizen, new(App, Item, Template, null, "Dòng tôi tự thêm", null, null), "Bearer t", default);
        var unmatched = await service.Assist(Citizen, new(App, Item, Template, null, "Dòng tôi tự thêm", null, null), "Bearer t", default);
        Assert.Equal(4, model.Calls);
        Assert.False(unmatched.MatchedTemplateLine);
        Assert.False(model.LastContext!.Matched);
    }

    [Fact]
    public async Task Source_rejects_template_outside_checklist_and_submitted_dossier()
    {
        var other = Guid.NewGuid();
        Assert.Equal("ai.template_not_in_checklist", (await Assert.ThrowsAsync<AiFailure>(() =>
            Source(new FakeHttp("DRAFT", Citizen)).Load(App, Citizen, Item, other, "Bearer t", default))).Code);
        Assert.Equal("ai.application_not_editable", (await Assert.ThrowsAsync<AiFailure>(() =>
            Source(new FakeHttp("UNDER_REVIEW", Citizen)).Load(App, Citizen, Item, Template, "Bearer t", default))).Code);
        Assert.Equal("ai.not_application_owner", (await Assert.ThrowsAsync<AiFailure>(() =>
            Source(new FakeHttp("DRAFT", Guid.NewGuid())).Load(App, Citizen, Item, Template, "Bearer t", default))).Code);
    }

    [Fact]
    public async Task Source_loads_public_template_without_citizen_token()
    {
        var http = new FakeHttp("NEED_REVISION", Citizen);
        var target = await Source(http).Load(App, Citizen, Item, Template, "Bearer t", default);
        Assert.Equal(("Đăng ký khai sinh", "Tờ khai đăng ký khai sinh (mẫu)", Procedure), (target.ProcedureTitle, target.TemplateName, target.ProcedureId));
        Assert.Contains($"/api/v1/public/form-templates/{Template}/download-docx", http.Unauthenticated);
        Assert.NotNull(FormTemplateLines.Extract(target.TemplateBytes));
    }

    private static (FormLineAssistService, FakeModel) Service()
    {
        var model = new FakeModel();
        var settings = new KnowledgeSettings(new ConfigurationBuilder().Build());
        return (new FormLineAssistService(new FakeSource(), model, new NoRetriever(), settings, new AssistResultCache()), model);
    }

    private static FormLineSource Source(FakeHttp http) => new(new HttpClient(http), new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Services:ApplicationWorkflow:BaseUrl"] = "http://workflow/", ["Services:DocumentForm:BaseUrl"] = "http://documents/"
    }).Build());

    private sealed class FakeSource : IFormLineSource
    {
        private readonly byte[] template = Form();
        public Task<FormLineTarget> Load(Guid applicationId, Guid citizenId, Guid checklistId, Guid templateId, string bearer, CancellationToken ct) =>
            Task.FromResult(new FormLineTarget(Procedure, "Đăng ký khai sinh", "DUNG_HAN", "Đúng hạn", "Tờ khai", "Tờ khai", template));
    }

    private sealed class FakeModel : IFormLineAssistant
    {
        public int Calls; public FormLineContext? LastContext;
        public Task<(FormLineModelReply Reply, string Model)> AssistLine(FormLineContext context, IReadOnlyList<FormLineTurn> conversation, string? question,
            IReadOnlyList<KnowledgeHit> sources, CancellationToken ct)
        {
            Calls++; LastContext = context;
            return Task.FromResult((new FormLineModelReply("Dòng này hỏi nơi bạn đang sống.", ["Ghi số nhà"], "Số 1 đường A", [], ["Căn cước"], null, []), "m"));
        }
    }

    private sealed class NoRetriever : IKnowledgeRetriever
    {
        public Task<KnowledgeHit[]> Search(string query, int topK, CancellationToken ct, bool expand = false) => throw new InvalidOperationException("RAG tắt thì không tìm nguồn.");
    }

    private sealed class FakeHttp(string status, Guid owner) : HttpMessageHandler
    {
        public readonly List<string> Unauthenticated = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Headers.Authorization is null) Unauthenticated.Add(path);
            if (path == $"/api/v1/applications/{App}")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new
                {
                    id = App, userId = owner, status, procedureId = Procedure, procedureTitle = "Đăng ký khai sinh", caseCode = "DUNG_HAN",
                    checklists = new object[] { new { id = Item, title = "Tờ khai", formTemplateId = (Guid?)null,
                        forms = new[] { new { formCode = "TK", formName = "Tờ khai đăng ký khai sinh (mẫu)", formTemplateId = Template, isMandatory = true } } } }
                }), Encoding.UTF8, "application/json") });
            if (path == $"/api/v1/public/form-templates/{Template}/download-docx")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Form()) });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static byte[] Docx(params (string Text, string? ParaId)[] paragraphs)
    {
        using var stream = new MemoryStream();
        using (var document = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var main = document.AddMainDocumentPart();
            var body = new Body();
            foreach (var (text, paraId) in paragraphs)
            {
                var p = new Paragraph(new Run(new Text(text)));
                if (paraId is not null) p.ParagraphId = new HexBinaryValue(paraId);
                body.Append(p);
            }
            main.Document = new Document(body);
        }
        return stream.ToArray();
    }
}
