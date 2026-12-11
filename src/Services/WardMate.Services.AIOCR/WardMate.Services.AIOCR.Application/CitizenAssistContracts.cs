using System.Text.RegularExpressions;

namespace WardMate.Services.AIOCR.Application;

// AI-CITIZEN-PRECHECK-01: AI chỉ HỖ TRỢ người dân tự rà soát hồ sơ trước khi gửi. Kết quả không phải kết quả tiền kiểm,
// không thay nhận xét cán bộ, không sửa hồ sơ và không chặn việc gửi. Không có trường "hợp lệ/đạt".
public static class CitizenAssessments
{
    public const string NoPointsFound = "NO_POINTS_FOUND";
    public const string HasPointsToReview = "HAS_POINTS_TO_REVIEW";
    public const string NotEnoughData = "NOT_ENOUGH_DATA";
    public static readonly string[] All = [NoPointsFound, HasPointsToReview, NotEnoughData];
}

public static class CitizenPointSeverities
{
    public const string ShouldReview = "SHOULD_REVIEW";
    public const string Info = "INFO";
    public static readonly string[] All = [ShouldReview, Info];
}

/// <summary>Một điểm mô hình nêu; ChecklistTitle là tên mục checklist đúng như đã gửi cho mô hình, null = điểm chung.</summary>
public sealed record CitizenModelPoint(string? ChecklistTitle, string Severity, string Message, string? HowToFix);
public sealed record CitizenModelReview(string Overall, string Summary, CitizenModelPoint[] Points,
    DossierCrossCheck[] CrossChecks, string[] MissingRequired);

public sealed record CitizenAssistFile(string Kind, Guid Id, string FileName, bool Analyzed, string? SkipReason);
public sealed record CitizenAssistPoint(string Severity, string Message, string? HowToFix);
/// <summary>Kết quả theo một mục checklist. ChecklistId null = tệp chưa gắn mục giấy tờ nào.</summary>
public sealed record CitizenAssistItem(Guid? ChecklistId, string Title, bool Required, CitizenAssistFile[] Files, CitizenAssistPoint[] Points);
public sealed record CitizenAssistResult(Guid ApplicationId, DateTime AnalyzedAt, string ApplicationStatus, string Model,
    string Overall, string Summary, CitizenAssistItem[] Items, CitizenAssistPoint[] GeneralPoints,
    DossierCrossCheck[] CrossChecks, string[] MissingRequired, string Disclaimer, bool Cached = false);

public interface ICitizenDossierReviewer
{
    Task<(CitizenModelReview Review, string Model)> ReviewForCitizen(DossierBundle bundle, CancellationToken ct);
}

public static class CitizenAssist
{
    public const string Disclaimer = "Kết quả do AI tạo ra chỉ mang tính hỗ trợ, không phải kết quả tiền kiểm hay quyết định của cán bộ. Bạn tự kiểm tra lại trước khi gửi.";
    public const string VerifyDisclaimer = "Kết quả do AI tạo ra chỉ mang tính hỗ trợ kiểm tra giấy tờ, không phải kết quả tiền kiểm hay quyết định của cán bộ. Hãy tự kiểm tra lại.";

    /// <summary>Người dân chỉ dùng AI hỗ trợ khi còn sửa được hồ sơ.</summary>
    public static bool CitizenEditable(string? status) => status is "DRAFT" or "NEED_REVISION";

    public static AiFailure NotEditable() => new(409, "ai.application_not_editable",
        "Hồ sơ đã gửi. AI hỗ trợ chỉ dùng khi bạn còn sửa được hồ sơ (bản nháp hoặc đang chờ bổ sung).");

    /// <summary>Che bớt dãy số dài (số định danh, số giấy tờ): giữ 4 số đầu và 3 số cuối, ví dụ 0012…789.</summary>
    public static string? Mask(string? text) => text is null ? null
        : Regex.Replace(text, @"\d{9,}", m => m.Value[..4] + "…" + m.Value[^3..]);

    /// <summary>Mô tả yêu cầu kèm theo của mục checklist cho prompt; null khi không có gì thêm.</summary>
    public static string? Requirement(string? copyType, int quantity, string? quantityText, string? conditionNote, string? itemNote)
    {
        var parts = new List<string>();
        var copy = copyType?.Trim().ToUpperInvariant() switch
        {
            null or "" => null,
            "ORIGINAL" => "bản chính",
            "CERTIFIED_COPY" => "bản sao có chứng thực",
            "COPY" => "bản sao",
            "ORIGINAL_OR_CERTIFIED_COPY" or "ORIGINAL_OR_COPY" => "bản chính hoặc bản sao",
            var other => other.ToLowerInvariant().Replace('_', ' ')
        };
        if (copy is not null) parts.Add(copy);
        if (!string.IsNullOrWhiteSpace(quantityText)) parts.Add("số lượng: " + quantityText.Trim());
        else if (quantity > 1) parts.Add("số lượng: " + quantity);
        if (!string.IsNullOrWhiteSpace(conditionNote)) parts.Add("điều kiện: " + conditionNote.Trim());
        if (!string.IsNullOrWhiteSpace(itemNote)) parts.Add("ghi chú: " + itemNote.Trim());
        var text = string.Join("; ", parts);
        return text.Length == 0 ? null : text.Length > 600 ? text[..600] : text;
    }

    /// <summary>Ghép kết quả mô hình với danh sách tệp thật của hồ sơ, che số dài, bổ sung mục bắt buộc chưa có tệp và hậu kiểm kết luận.</summary>
    public static CitizenAssistResult Build(DossierBundle bundle, CitizenModelReview review, string model, DateTime analyzedAt)
    {
        review = Guard(bundle, review);
        static CitizenAssistPoint Point(CitizenModelPoint p) => new(p.Severity, Mask(p.Message)!, Mask(p.HowToFix));
        static CitizenAssistFile File(DossierFile f) => new(f.Kind, f.Id, f.FileName, f.SkipReason is null, f.SkipReason);
        static string Key(string? s) => (s ?? "").Trim().ToLowerInvariant();
        var titles = bundle.Checklist.ToDictionary(c => c.Id, c => Key(c.Title));
        var items = bundle.Checklist.Select(c => new CitizenAssistItem(c.Id, c.Title, c.IsRequired,
            bundle.Files.Where(f => f.ChecklistId == c.Id).Select(File).ToArray(),
            review.Points.Where(p => p.ChecklistTitle is not null && Key(p.ChecklistTitle) == titles[c.Id]).Select(Point).ToArray())).ToList();
        var orphans = bundle.Files.Where(f => f.ChecklistId is not Guid id || !titles.ContainsKey(id)).Select(File).ToArray();
        if (orphans.Length > 0) items.Add(new(null, "Tệp chưa gắn mục giấy tờ", false, orphans, []));
        var matched = review.Points.Where(p => p.ChecklistTitle is not null && titles.ContainsValue(Key(p.ChecklistTitle))).ToHashSet();
        var general = review.Points.Where(p => !matched.Contains(p)).Select(Point).ToArray();

        // Mục bắt buộc không có tệp nào phân tích được thì luôn được nêu, kể cả khi mô hình bỏ sót.
        var missing = review.MissingRequired.Select(x => Mask(x)!)
            .Concat(bundle.Checklist.Where(c => c.IsRequired && !bundle.Files.Any(f => f.ChecklistId == c.Id && f.SkipReason is null)).Select(c => c.Title))
            .Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var checks = review.CrossChecks.Select(c => c with
            { ValueInForm = Mask(c.ValueInForm), ValueInDocument = Mask(c.ValueInDocument), Note = Mask(c.Note) }).ToArray();
        var overall = review.Overall;
        if (overall == CitizenAssessments.NoPointsFound && (missing.Length > 0 || checks.Any(c => c.Result == CrossCheckResults.Mismatch)
            || review.Points.Any(p => p.Severity == CitizenPointSeverities.ShouldReview)))
            overall = CitizenAssessments.HasPointsToReview;
        return new(bundle.ApplicationId, analyzedAt, bundle.ApplicationStatus, model, overall, Mask(review.Summary)!, items.ToArray(),
            general, checks, missing, Disclaimer);
    }

    // AI-DOSSIER-GUARD-01 cho người dân: tệp giống tờ khai nằm ở mục giấy tờ → điểm SHOULD_REVIEW của đúng mục, bỏ đối chiếu lấy từ tệp đó;
    // mục AI gọi là "thiếu" nhưng đã có tệp → điểm "có thể sai loại" thay vì "thiếu".
    internal static CitizenModelReview Guard(DossierBundle bundle, CitizenModelReview review)
    {
        var copies = DossierGuard.FormCopies(bundle);
        var wrongType = review.MissingRequired.Select(m => (Missing: m, Item: DossierGuard.ItemWithFile(bundle, m))).Where(x => x.Item is not null).ToArray();
        var added = copies.Select(c => new CitizenModelPoint(c.ChecklistTitle, CitizenPointSeverities.ShouldReview,
                $"Tệp \"{c.File.FileName}\" có nội dung giống tờ khai, không phải giấy tờ mục này yêu cầu.",
                $"Thay bằng ảnh hoặc bản scan của giấy tờ \"{c.ChecklistTitle}\" thật."))
            .Concat(wrongType.Where(x => !copies.Any(c => c.File.ChecklistId == x.Item!.Id)).Select(x => new CitizenModelPoint(x.Item!.Title, CitizenPointSeverities.ShouldReview,
                "Mục này đã có tệp nhưng AI không thấy đúng loại giấy tờ yêu cầu.", "Mở tệp đã tải lên và kiểm tra lại đúng giấy tờ của mục này.")))
            .ToArray();
        if (added.Length == 0 && copies.Length == 0) return review;
        return review with
        {
            Points = review.Points.Concat(added).ToArray(),
            MissingRequired = review.MissingRequired.Except(wrongType.Select(x => x.Missing)).ToArray(),
            CrossChecks = review.CrossChecks.Where(c => !DossierGuard.FromCopy(c.SourceDocument, copies)).ToArray(),
            Overall = review.Overall == CitizenAssessments.NoPointsFound ? CitizenAssessments.HasPointsToReview : review.Overall
        };
    }

}
