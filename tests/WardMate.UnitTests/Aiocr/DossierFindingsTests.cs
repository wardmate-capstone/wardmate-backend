using WardMate.Services.AIOCR.Application;
using WardMate.Services.AIOCR.Infrastructure;

namespace WardMate.UnitTests.Aiocr;

// AI-REVIEW-COMMENT-01: phát hiện của AI phải gắn đúng mục checklist thật để cán bộ bấm "Thêm vào nhận xét".
public sealed class DossierFindingsTests
{
    private static readonly Guid FormItem = Guid.NewGuid(), CccdItem = Guid.NewGuid(), BirthItem = Guid.NewGuid();

    private static DossierBundle Bundle(params DossierFile[] extra) => new(Guid.NewGuid(), "UNDER_REVIEW", "Đăng ký khai sinh",
        [new(FormItem, "Tờ khai đăng ký khai sinh", true, null, true), new(CccdItem, "Bản sao CCCD của người đi đăng ký", true),
         new(BirthItem, "Giấy chứng sinh", true)],
        [new("SUBMISSION", Guid.NewGuid(), FormItem, "Tờ khai đăng ký khai sinh", "to-khai.docx", "Họ tên: A", null, null),
         new("SUPPORTING_DOCUMENT", Guid.NewGuid(), CccdItem, "Bản sao CCCD của người đi đăng ký", "cccd.jpg", null, [1], null), .. extra]);

    private static DossierModelReview Review(string[] missing, string[] issues, DossierCrossCheck[] checks, DossierModelFinding[]? findings) =>
        new(DossierAssessments.NeedsAttention, "Có vấn đề.", [], checks, missing, issues, "Đề nghị bổ sung.", findings);

    [Fact]
    public void Model_findings_are_attached_to_real_checklist_items_only()
    {
        var findings = DossierFindings.Build(Bundle(), Review([], [], [],
        [
            new("giấy chứng sinh", "Chưa có Giấy chứng sinh.", "Đề nghị Ông/Bà bổ sung Giấy chứng sinh."),
            new("Bản sao CCCD của người đi đăng ký", "Ảnh CCCD bị mờ.", null),
            new("Sổ hộ khẩu", "Thiếu sổ hộ khẩu.", "Bổ sung sổ hộ khẩu."),   // mục không có trong hồ sơ → không gắn bừa
            new(null, "Ngày sinh trong tờ khai ghi sai định dạng.", "Ghi ngày sinh theo dạng dd/mm/yyyy.")
        ]));

        Assert.Equal(4, findings.Count);
        Assert.Equal(("F1", "CHECKLIST_ITEM", BirthItem.ToString(), "Giấy chứng sinh", "Đề nghị Ông/Bà bổ sung Giấy chứng sinh."),
            (findings[0].Id, findings[0].TargetType, findings[0].TargetId, findings[0].TargetLabel, findings[0].SuggestedComment));
        Assert.Equal(CccdItem.ToString(), findings[1].TargetId);
        Assert.Equal("Ảnh CCCD bị mờ.", findings[1].SuggestedComment);           // thiếu câu gợi ý thì dùng nội dung phát hiện
        Assert.Null(findings[2].TargetType);
        Assert.Null(findings[3].TargetId);
    }

    [Fact]
    public void Without_model_findings_builds_them_from_missing_items_issues_and_mismatches()
    {
        var findings = DossierFindings.Build(Bundle(), Review(
            ["Giấy chứng sinh"],
            ["Mục \"Bản sao CCCD của người đi đăng ký\": ảnh bị lóa, không đọc được số định danh."],
            [new("Họ tên", "NGUYỄN VĂN A", "NGUYỄN VĂN B", "cccd.jpg", CrossCheckResults.Mismatch, null),
             new("Ngày sinh", "01/01/2000", "01/01/2000", "cccd.jpg", CrossCheckResults.Match, null)],
            null));

        Assert.Equal(new[] { DossierFindings.Missing, DossierFindings.Issue, DossierFindings.Mismatch }, findings.Select(f => f.Kind));
        Assert.Equal(BirthItem.ToString(), findings[0].TargetId);
        Assert.Equal("Hồ sơ còn thiếu \"Giấy chứng sinh\". Đề nghị Ông/Bà bổ sung.", findings[0].SuggestedComment);
        Assert.Equal(CccdItem.ToString(), findings[1].TargetId);
        Assert.Equal(CccdItem.ToString(), findings[2].TargetId);                // theo tệp nguồn cccd.jpg
        Assert.Contains("NGUYỄN VĂN B", findings[2].Message);
    }

    [Fact]
    public void Parser_accepts_findings_and_keeps_old_answers_valid()
    {
        var review = GeminiAssistant.ParseDossierReview("""
            {"overallAssessment":"NEEDS_ATTENTION","summary":"s","extractedFields":[],"crossChecks":[],"missingItems":[],"issues":["x"],
             "suggestedComment":null,"findings":[{"checklistTitle":"Giấy chứng sinh","message":"Thiếu","suggestedComment":"Bổ sung"}]}
            """);
        Assert.Equal("Giấy chứng sinh", Assert.Single(review.Findings!).ChecklistTitle);

        var old = GeminiAssistant.ParseDossierReview("""
            {"overallAssessment":"NEEDS_ATTENTION","summary":"s","extractedFields":[],"crossChecks":[],"missingItems":[],"issues":["x"],"suggestedComment":null}
            """);
        Assert.Null(old.Findings);
        Assert.Throws<AiFailure>(() => GeminiAssistant.ParseDossierReview("""
            {"overallAssessment":"NEEDS_ATTENTION","summary":"s","extractedFields":[],"crossChecks":[],"missingItems":[],"issues":[],
             "suggestedComment":null,"findings":[{"checklistTitle":null,"message":" ","suggestedComment":null}]}
            """));
    }
}
