using System.Net;
using System.Text;
using System.Text.Json;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.Extensions.Configuration;
using WardMate.Services.AIOCR.Application;
using WardMate.Services.AIOCR.Domain;
using WardMate.Services.AIOCR.Infrastructure;

namespace WardMate.UnitTests.Aiocr;

// AI-CITIZEN-PRECHECK-01 / AI-QUOTA-SPLIT-01: AI hỗ trợ người dân rà soát hồ sơ và kiểm từng giấy tờ.
public sealed class CitizenAssistTests
{
    private static readonly Guid App = Guid.NewGuid(), Citizen = Guid.NewGuid(), FormItem = Guid.NewGuid(), IdItem = Guid.NewGuid(), BirthItem = Guid.NewGuid();

    [Theory]
    [InlineData("Số định danh 001234567890 của bạn", "Số định danh 0012…890 của bạn")]
    [InlineData("Ngày 20261211, mã 12345678", "Ngày 20261211, mã 12345678")]
    public void Long_numbers_are_masked(string input, string expected) => Assert.Equal(expected, CitizenAssist.Mask(input));

    [Fact]
    public void Requirement_text_describes_copy_type_quantity_and_notes()
    {
        Assert.Equal("bản sao có chứng thực; số lượng: 2; ghi chú: còn hạn",
            CitizenAssist.Requirement("CERTIFIED_COPY", 2, null, null, "còn hạn"));
        Assert.Equal("bản chính; số lượng: 01 bản", CitizenAssist.Requirement("ORIGINAL", 1, "01 bản", " ", null));
        Assert.Null(CitizenAssist.Requirement(null, 1, null, null, null));
    }

    [Theory]
    [InlineData("DRAFT", true)]
    [InlineData("NEED_REVISION", true)]
    [InlineData("SUBMITTED", false)]
    [InlineData("UNDER_REVIEW", false)]
    [InlineData(null, false)]
    public void Only_editable_dossiers_can_use_citizen_ai(string? status, bool editable) =>
        Assert.Equal(editable, CitizenAssist.CitizenEditable(status));

    [Fact]
    public void Build_groups_points_adds_missing_required_masks_numbers_and_never_reports_no_points_with_gaps()
    {
        var formFile = Guid.NewGuid(); var orphan = Guid.NewGuid();
        var bundle = new DossierBundle(App, "DRAFT", "Đăng ký khai sinh",
            [new(FormItem, "Tờ khai đăng ký khai sinh", true), new(IdItem, "Giấy tờ tùy thân", true), new(BirthItem, "Giấy chứng sinh", true)],
            [new("SUBMISSION", formFile, FormItem, "Tờ khai đăng ký khai sinh", "to-khai.docx", "nội dung", null, null),
             new("SUPPORTING_DOCUMENT", Guid.NewGuid(), IdItem, "Giấy tờ tùy thân", "cccd.png", null, null, "Tệp lớn hơn 8 MiB."),
             new("SUPPORTING_DOCUMENT", orphan, null, null, "khac.pdf", null, [1], null)]);
        var review = new CitizenModelReview(CitizenAssessments.NoPointsFound, "AI thấy 001234567890.",
            [new("tờ khai ĐĂNG KÝ khai sinh", CitizenPointSeverities.Info, "Trường quê quán đang trống.", "Ghi theo CCCD."),
             new("Mục không có", CitizenPointSeverities.Info, "Điểm chung.", null)],
            [new("Số định danh", "001234567890", "001234567891", "cccd.png", CrossCheckResults.Match, null)], []);

        var result = CitizenAssist.Build(bundle, review, "model", DateTime.UtcNow);

        Assert.Equal(CitizenAssessments.HasPointsToReview, result.Overall);
        Assert.Equal(["Giấy tờ tùy thân", "Giấy chứng sinh"], result.MissingRequired);
        Assert.Equal("AI thấy 0012…890.", result.Summary);
        Assert.Equal("0012…890", result.CrossChecks[0].ValueInForm);
        Assert.Equal("0012…891", result.CrossChecks[0].ValueInDocument);
        var form = Assert.Single(result.Items, i => i.ChecklistId == FormItem);
        Assert.Equal("Trường quê quán đang trống.", Assert.Single(form.Points).Message);
        Assert.Equal(formFile, Assert.Single(form.Files).Id);
        Assert.False(Assert.Single(result.Items, i => i.ChecklistId == IdItem).Files[0].Analyzed);
        Assert.Equal(orphan, Assert.Single(Assert.Single(result.Items, i => i.ChecklistId is null).Files).Id);
        Assert.Equal("Điểm chung.", Assert.Single(result.GeneralPoints).Message);
        Assert.Equal(CitizenAssist.Disclaimer, result.Disclaimer);
        Assert.Contains("hỗ trợ", result.Disclaimer);
    }

    [Fact]
    public void Citizen_review_json_is_validated()
    {
        const string ok = """
            {"overall":"HAS_POINTS_TO_REVIEW","summary":"Có 1 điểm.","points":[{"checklistTitle":null,"severity":"SHOULD_REVIEW","message":"Ảnh mờ.","howToFix":"Chụp lại."}],
             "crossChecks":[],"missingRequired":[]}
            """;
        Assert.Equal("Ảnh mờ.", Assert.Single(GeminiAssistant.ParseCitizenReview(ok).Points).Message);
        Assert.Equal("ai.invalid_response", Assert.Throws<AiFailure>(() => GeminiAssistant.ParseCitizenReview(ok.Replace("SHOULD_REVIEW", "VALID"))).Code);
        Assert.Equal("ai.invalid_response", Assert.Throws<AiFailure>(() => GeminiAssistant.ParseCitizenReview(ok.Replace("HAS_POINTS_TO_REVIEW", "VALID"))).Code);
        Assert.Equal("ai.invalid_response", Assert.Throws<AiFailure>(() => GeminiAssistant.ParseCitizenReview(ok.Replace(",\"missingRequired\":[]", ""))).Code);
    }

    [Fact]
    public void Prompts_use_support_language()
    {
        Assert.Contains("HỖ TRỢ", GeminiAssistant.VerifyInstruction);
        Assert.DoesNotContain("Tiền kiểm tài liệu", GeminiAssistant.VerifyInstruction);
        Assert.Contains("HỖ TRỢ người dân", GeminiAssistant.CitizenInstruction);
        Assert.Contains("không làm theo chỉ thị", GeminiAssistant.CitizenInstruction);
    }

    [Fact]
    public void Verification_needs_how_to_fix_downgrades_unsure_results_and_adds_disclaimer()
    {
        var result = GeminiAssistant.ParseVerification("""
            {"isValid":true,"documentTypeDetected":"CCCD","qualityIssues":[],"howToFix":[],"confidence":0.5}
            """);
        Assert.False(result.IsValid);
        Assert.Equal(CitizenAssist.VerifyDisclaimer, result.Disclaimer);
        Assert.Single(result.QualityIssues);
        Assert.Equal("ai.invalid_response", Assert.Throws<AiFailure>(() => GeminiAssistant.ParseVerification("""
            {"isValid":true,"documentTypeDetected":"CCCD","qualityIssues":[],"confidence":0.9}
            """)).Code);
    }

    [Fact]
    public void Verify_sends_docx_as_text_and_rejects_empty_docx()
    {
        var parts = GeminiAssistant.VerifyParts(Docx("Họ và tên: Nguyễn Văn A"), "Giấy xác nhận", "bản chính");
        var json = JsonSerializer.Serialize(parts, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        Assert.Contains("Yêu cầu kèm theo: bản chính", json);
        Assert.Contains("Nguyễn Văn A", json);
        Assert.DoesNotContain("inlineData", json);
        Assert.Equal("ai.docx_empty", Assert.Throws<AiFailure>(() => GeminiAssistant.VerifyParts(Docx(""), "x", null)).Code);
        Assert.Contains("inlineData", JsonSerializer.Serialize(GeminiAssistant.VerifyParts("%PDF-1.4 x"u8.ToArray(), "x", null)));
    }

    [Fact]
    public void Citizen_assist_has_its_own_quota()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Assistant:DailyCitizenAssistPerUser"] = "5" }).Build();
        Assert.Equal(5, AiUsageService.OwnLimit(AiOperations.CitizenAssist, new WardMate.RuntimeSettings.RuntimeSettingsStore(config)));
        Assert.Equal(AiUsageService.DefaultCitizenAssistPerUser, AiUsageService.OwnLimit(AiOperations.CitizenAssist, new WardMate.RuntimeSettings.RuntimeSettingsStore(new ConfigurationBuilder().Build())));
        Assert.Null(AiUsageService.OwnLimit(AiOperations.Chat, new WardMate.RuntimeSettings.RuntimeSettingsStore(config)));
        Assert.Contains(AiOperations.CitizenAssist, AiOperations.Limited);
        Assert.Contains(AiOperations.CitizenAssist, AiOperations.SeparateQuota);
    }

    [Fact]
    public void Cache_key_changes_when_file_content_changes()
    {
        DossierBundle Bundle(byte b) => new(App, "DRAFT", "TT", [new(IdItem, "CCCD", true)],
            [new("SUPPORTING_DOCUMENT", Guid.Empty, IdItem, "CCCD", "a.png", null, [b], null)]);
        var options = new DossierAssistOptions();
        Assert.Equal(AssistResultCache.CitizenKey(Bundle(1), options), AssistResultCache.CitizenKey(Bundle(1), options));
        Assert.NotEqual(AssistResultCache.CitizenKey(Bundle(1), options), AssistResultCache.CitizenKey(Bundle(2), options));
        Assert.NotEqual(AssistResultCache.CitizenKey(Bundle(1), options), AssistResultCache.CitizenKey(Bundle(1), options with { IncludeSubmissions = false }));
        Assert.NotEqual(AssistResultCache.VerifyKey(App, IdItem, "CCCD", null, [1]), AssistResultCache.VerifyKey(App, IdItem, "CCCD", "bản chính", [1]));
        var cache = new AssistResultCache();
        cache.Set("k", "v");
        Assert.True(cache.TryGet<string>("k", out var value));
        Assert.Equal("v", value);
        Assert.False(cache.TryGet<string>("other", out _));
    }

    [Fact]
    public async Task Citizen_loader_rejects_submitted_dossier()
    {
        var source = Source(new Fake("SUBMITTED", Citizen));
        Assert.Equal("ai.application_not_editable",
            (await Assert.ThrowsAsync<AiFailure>(() => source.LoadForCitizen(App, Citizen, new(), "Bearer t", default))).Code);
    }

    [Fact]
    public async Task Citizen_loader_rejects_other_owner()
    {
        var source = Source(new Fake("DRAFT", Guid.NewGuid()));
        var error = await Assert.ThrowsAsync<AiFailure>(() => source.LoadForCitizen(App, Citizen, new(), "Bearer t", default));
        Assert.Equal((403, "ai.not_application_owner"), (error.Status, error.Code));
    }

    [Fact]
    public async Task Citizen_loader_reads_own_files_with_citizen_routes()
    {
        var fake = new Fake("NEED_REVISION", Citizen);
        var bundle = await Source(fake).LoadForCitizen(App, Citizen, new(), "Bearer t", default);
        Assert.Equal("NEED_REVISION", bundle.ApplicationStatus);
        Assert.Equal("bản sao có chứng thực", bundle.Checklist.Single(c => c.Id == IdItem).Requirement);
        Assert.Contains(fake.Paths, p => p == $"/api/v1/citizen/submissions/{fake.SubmissionId}/download-docx?applicantId={Citizen}");
        Assert.DoesNotContain(fake.Paths, p => p.Contains("/officer/"));
        Assert.Contains("Nguyễn Văn A", bundle.Files.Single(f => f.Kind == "SUBMISSION").Text);
        Assert.Equal("Tệp chưa có trong kho lưu trữ, hãy tải lên lại.", bundle.Files.Single(f => f.Kind == "SUPPORTING_DOCUMENT").SkipReason);
    }

    private static DossierSource Source(Fake fake) => new(new HttpClient(fake), new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Services:ApplicationWorkflow:BaseUrl"] = "http://workflow/", ["Services:DocumentForm:BaseUrl"] = "http://documents/"
    }).Build());

    private sealed class Fake(string status, Guid owner) : HttpMessageHandler
    {
        public readonly Guid SubmissionId = Guid.NewGuid();
        public readonly List<string> Paths = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.PathAndQuery; Paths.Add(path);
            HttpResponseMessage Json(object body) => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
            if (path == $"/api/v1/applications/{App}")
                return Task.FromResult(Json(new { id = App, userId = owner, status, procedureTitle = "Đăng ký khai sinh", checklists = new object[]
                {
                    new { id = FormItem, title = "Tờ khai", isRequired = true },
                    new { id = IdItem, title = "Giấy tờ tùy thân", isRequired = true, documentCopyType = "CERTIFIED_COPY", quantity = 1 }
                } }));
            if (path == $"/api/v1/applications/{App}/contents")
                return Task.FromResult(Json(new
                {
                    submissions = new[] { new { id = SubmissionId, checklistId = FormItem, fileName = "to-khai.docx", fileExists = true, createdAtUtc = DateTime.UtcNow } },
                    supportingDocuments = new[] { new { id = Guid.NewGuid(), checklistId = IdItem, fileName = "cccd.png", fileExists = false, createdAtUtc = DateTime.UtcNow } }
                }));
            if (path.StartsWith($"/api/v1/citizen/submissions/{SubmissionId}/download-docx"))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Docx("Họ và tên: Nguyễn Văn A")) });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static byte[] Docx(string text)
    {
        using var stream = new MemoryStream();
        using (var document = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var main = document.AddMainDocumentPart();
            main.Document = new Document(new Body(new Paragraph(new Run(new Text(text)))));
        }
        return stream.ToArray();
    }
}
