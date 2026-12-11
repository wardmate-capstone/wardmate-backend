using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using WardMate.Services.AIOCR.Application;
using WardMate.Services.AIOCR.Domain;
using WardMate.Services.AIOCR.Infrastructure;

namespace WardMate.UnitTests.Aiocr;

// AI-OFFICER-ASSIST-01 sửa 11/12/2026, AI-DOSSIER-GUARD-01, AI-REVIEW-STABLE-01: hồ sơ HS-…114 nộp bản Word Mẫu 09/ĐK vào mục Giấy chứng nhận.
public sealed class DossierGuardTests
{
    private static readonly Guid FormItem = Guid.NewGuid(), CertificateItem = Guid.NewGuid();
    private const string Certificate = "Bản gốc Giấy chứng nhận đã cấp", Submission = "Mau so 09-DK.docx", Copy = "Mau_09_DK_da_dien.docx";
    private static readonly JsonSerializerOptions Readable = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static string Form(string name, string address, bool withNumber = true) => string.Join('\n',
        (withNumber ? "Mẫu số 09/ĐK\n" : "") + "ĐƠN ĐĂNG KÝ BIẾN ĐỘNG ĐẤT ĐAI, TÀI SẢN GẮN LIỀN VỚI ĐẤT",
        "Kính gửi: ……………", "Họ, chữ đệm và tên: " + name, "Địa chỉ: " + address, "Nội dung biến động: ……………",
        "Lý do biến động: ……………", "Số phát hành Giấy chứng nhận: ……………", "Người viết đơn ký, ghi rõ họ tên");

    private static DossierBundle Bundle(DossierFile certificateFile, bool certificateIsForm = false) => new(Guid.NewGuid(), "UNDER_REVIEW",
        "Đăng ký biến động đất đai",
        [new(FormItem, "Đơn đăng ký biến động (Mẫu 09/ĐK)", true, null, true), new(CertificateItem, Certificate, true, "Bản chính, 1 bản", certificateIsForm)],
        [new("SUBMISSION", Guid.NewGuid(), FormItem, "Đơn đăng ký biến động (Mẫu 09/ĐK)", Submission, Form("nguyễn văn minh", "……………"), null, null), certificateFile]);

    private static DossierFile CopyFile(bool withNumber = true) =>
        new("SUPPORTING_DOCUMENT", Guid.NewGuid(), CertificateItem, Certificate, Copy, Form("NGUYỄN VĂN MINH", "Số 12 đường A", withNumber), null, null);

    private static DossierFile Photo() => new("SUPPORTING_DOCUMENT", Guid.NewGuid(), CertificateItem, Certificate, "gcn.jpg", null, [1, 2, 3], null);

    // Kết quả lần 1 của hồ sơ thật: AI lấy họ tên trong bản Word đã điền làm "giấy tờ" để so, kết luận khớp.
    private static DossierModelReview Wrong() => new(DossierAssessments.NoIssuesFound, "Không phát hiện sai sót.",
        [new("Họ tên người nộp", "NGUYỄN VĂN MINH", Copy), new("Họ tên trong tờ khai", "nguyễn văn minh", Submission)],
        [new("Họ tên người sử dụng đất", "nguyễn văn minh", "NGUYỄN VĂN MINH", Copy, CrossCheckResults.Match, null)],
        [Certificate], [], null);

    [Theory]
    [InlineData(true)]   // cùng số hiệu "Mẫu số 09/ĐK"
    [InlineData(false)]  // không có số hiệu, nhận ra nhờ các nhãn trùng nhau dù giá trị đã điền khác
    public void Docx_copy_of_the_form_in_a_document_item_is_detected(bool withNumber)
    {
        var copy = Assert.Single(DossierGuard.FormCopies(Bundle(CopyFile(withNumber))));
        Assert.Equal((Copy, Certificate, Submission), (copy.File.FileName, copy.ChecklistTitle, copy.SubmissionName));
        Assert.Equal("09/ĐK", DossierGuard.FormNumber("Mẫu số 09/ĐK\nĐƠN"));
    }

    [Fact]
    public void Real_documents_and_form_items_are_not_flagged()
    {
        Assert.Empty(DossierGuard.FormCopies(Bundle(Photo())));
        Assert.Empty(DossierGuard.FormCopies(Bundle(CopyFile(), certificateIsForm: true)));
        var other = new DossierFile("SUPPORTING_DOCUMENT", Guid.NewGuid(), CertificateItem, Certificate, "gcn.docx",
            "GIẤY CHỨNG NHẬN QUYỀN SỬ DỤNG ĐẤT\nNgười sử dụng đất: Nguyễn Văn Minh\nThửa đất số: 12\nTờ bản đồ số: 3\nDiện tích: 100 m2\nMục đích sử dụng: đất ở", null, null);
        Assert.Empty(DossierGuard.FormCopies(Bundle(other)));
    }

    [Fact]
    public void Officer_review_with_a_form_copy_never_says_no_issues()
    {
        var review = DossierGuard.Apply(Bundle(CopyFile()), Wrong());
        Assert.Equal(DossierAssessments.NeedsAttention, review.OverallAssessment);
        Assert.Contains(review.Issues, i => i.Contains($"Tệp \"{Copy}\" ở mục \"{Certificate}\" có nội dung giống tờ khai"));
        Assert.Empty(review.CrossChecks);                                   // không còn đối chiếu lấy nguồn từ bản sao tờ khai
        Assert.All(review.ExtractedFields, f => Assert.Equal(Submission, f.Source));
        Assert.Empty(review.MissingItems);                                  // mục đã có tệp: không nói "thiếu"
        Assert.Contains(review.Issues, i => i.Contains($"Mục \"{Certificate}\" đã có tệp"));
    }

    [Fact]
    public void Clean_dossier_keeps_the_model_result()
    {
        var clean = new DossierModelReview(DossierAssessments.NoIssuesFound, "Không thấy vấn đề.", [new("Họ tên", "nguyễn văn minh", Submission)],
            [new("Họ tên", "nguyễn văn minh", "NGUYỄN VĂN MINH", "gcn.jpg", CrossCheckResults.Match, null)], [], [], null);
        Assert.Equal(clean.OverallAssessment, DossierGuard.Apply(Bundle(Photo()), clean).OverallAssessment);
        Assert.Single(DossierGuard.Apply(Bundle(Photo()), clean).CrossChecks);
    }

    [Fact]
    public void Citizen_result_puts_the_wrong_type_point_on_the_certificate_item()
    {
        var model = new CitizenModelReview(CitizenAssessments.NoPointsFound, "Chưa thấy điểm cần xem lại.", [],
            [new("Họ tên", "nguyễn văn minh", "NGUYỄN VĂN MINH", Copy, CrossCheckResults.Match, null)], [Certificate]);
        var result = CitizenAssist.Build(Bundle(CopyFile()), model, "m", DateTime.UtcNow);
        Assert.Equal(CitizenAssessments.HasPointsToReview, result.Overall);
        var item = Assert.Single(result.Items, i => i.ChecklistId == CertificateItem);
        Assert.Contains(item.Points, p => p.Severity == CitizenPointSeverities.ShouldReview && p.Message.Contains("giống tờ khai"));
        Assert.Empty(result.CrossChecks);
        Assert.DoesNotContain(Certificate, result.MissingRequired);
    }

    [Fact]
    public void Officer_reply_is_parsed_and_downgraded_when_it_lists_issues()
    {
        var review = GeminiAssistant.ParseDossierReview("""
            {"overallAssessment":"NO_ISSUES_FOUND","summary":"s","extractedFields":[],"crossChecks":[],"missingItems":[],
             "issues":["Tờ khai bỏ trống Địa chỉ."],"suggestedComment":null}
            """);
        Assert.Equal(DossierAssessments.NeedsAttention, review.OverallAssessment);
        Assert.Throws<AiFailure>(() => GeminiAssistant.ParseDossierReview("""{"overallAssessment":"OK","summary":"s"}"""));
    }

    [Fact]
    public void Officer_prompt_and_parts_mark_form_items_and_requirements()
    {
        var json = JsonSerializer.Serialize(GeminiAssistant.DossierParts(Bundle(CopyFile()), true), Readable);
        Assert.Contains("Đơn đăng ký biến động (Mẫu 09/ĐK) (bắt buộc) (tờ khai theo mẫu)", json);
        Assert.Contains(Certificate + " (bắt buộc) (giấy tờ: cần ảnh/bản scan của giấy thật) — yêu cầu: Bản chính, 1 bản", json);
        Assert.Contains("(0) với MỖI tệp, xác định loại giấy tờ thực tế", GeminiAssistant.OfficerInstruction);
        Assert.Contains("chỉ trích extractedFields từ tệp TỜ KHAI", GeminiAssistant.OfficerInstruction);
        Assert.Contains("Không dùng một tờ khai/đơn khác", GeminiAssistant.OfficerInstruction);
        Assert.Contains("ĐÚNG LOẠI", GeminiAssistant.CitizenInstruction);
    }

    [Fact]
    public void Review_operations_use_low_temperature_and_optional_review_model()
    {
        var plain = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Gemini:Model"] = "base" }).Build();
        Assert.Equal("base", GeminiAssistant.ModelFor(AiOperations.DossierAssist, plain));
        Assert.Equal(GeminiAssistant.DefaultReviewTemperature, GeminiAssistant.TemperatureFor(AiOperations.DossierAssist, plain));
        Assert.Equal(GeminiAssistant.DefaultReviewTemperature, GeminiAssistant.TemperatureFor(AiOperations.CitizenAssist, plain));
        Assert.Equal(GeminiAssistant.DefaultReviewTemperature, GeminiAssistant.TemperatureFor(AiOperations.DocumentVerify, plain));
        Assert.Null(GeminiAssistant.TemperatureFor(AiOperations.Chat, plain));
        Assert.Null(GeminiAssistant.TemperatureFor(AiOperations.FormLineAssist, plain));

        var tuned = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Gemini:Model"] = "base", ["Gemini:ReviewModel"] = "strong", ["Gemini:ReviewTemperature"] = "-1" }).Build();
        Assert.Equal("strong", GeminiAssistant.ModelFor(AiOperations.CitizenAssist, tuned));
        Assert.Equal("base", GeminiAssistant.ModelFor(AiOperations.Chat, tuned));
        Assert.Null(GeminiAssistant.TemperatureFor(AiOperations.DossierAssist, tuned));
    }
}
