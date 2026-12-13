namespace WardMate.Services.AIOCR.Application;

// AI-REVIEW-COMMENT-01: biến kết quả AI rà soát thành danh sách phát hiện có gắn mục checklist,
// để cán bộ bấm "Thêm vào nhận xét" thay vì gõ lại. Chỉ gắn mục khi khớp tên mục thật của hồ sơ; không đoán mục.
public static class DossierFindings
{
    public const string Missing = "MISSING", Issue = "ISSUE", Mismatch = "MISMATCH";
    public const string ChecklistTarget = "CHECKLIST_ITEM";
    public const int MaxFindings = 50, MaxComment = 2000;

    public static IReadOnlyList<DossierFinding> Build(DossierBundle bundle, DossierModelReview review)
    {
        var raw = new List<(string Kind, string Message, string? Comment, DossierChecklistItem? Item)>();
        if (review.Findings is { Length: > 0 } model)
        {
            raw.AddRange(model.Where(f => f is not null && !string.IsNullOrWhiteSpace(f.Message))
                .Select(f => (Issue, f.Message.Trim(), f.SuggestedComment, ByTitle(bundle, f.ChecklistTitle))));
            // Kiểm tra cứng (DossierGuard) luôn có mặt dù mô hình bỏ sót.
            foreach (var copy in DossierGuard.FormCopies(bundle))
                raw.Add((Issue, $"Tệp \"{copy.File.FileName}\" ở mục \"{copy.ChecklistTitle}\" có nội dung giống tờ khai \"{copy.SubmissionName}\", cần kiểm tra lại loại giấy tờ.",
                    $"Mục \"{copy.ChecklistTitle}\": tệp \"{copy.File.FileName}\" chưa đúng loại giấy tờ yêu cầu. Đề nghị Ông/Bà nộp ảnh hoặc bản scan của giấy tờ \"{copy.ChecklistTitle}\".",
                    bundle.Checklist.FirstOrDefault(c => c.Id == copy.File.ChecklistId)));
        }
        else
        {
            // Mô hình cũ/không trả findings: dựng từ các câu rời, gắn mục khi câu nhắc đúng tên mục.
            raw.AddRange(review.MissingItems.Where(m => !string.IsNullOrWhiteSpace(m))
                .Select(m => (Missing, m.Trim(), (string?)null, Mention(bundle, m))));
            raw.AddRange(review.Issues.Where(i => !string.IsNullOrWhiteSpace(i))
                .Select(i => (Issue, i.Trim(), (string?)null, Mention(bundle, i))));
            raw.AddRange(review.CrossChecks.Where(c => c.Result == CrossCheckResults.Mismatch)
                .Select(c => (Mismatch, $"Thông tin \"{c.Field}\" trong tờ khai ({c.ValueInForm ?? "trống"}) khác với giấy tờ ({c.ValueInDocument ?? "trống"}).",
                    (string?)null, BySourceFile(bundle, c.SourceDocument))));
        }
        return raw.DistinctBy(r => (r.Message.ToLowerInvariant(), r.Item?.Id)).Take(MaxFindings)
            .Select((r, i) => new DossierFinding($"F{i + 1}", r.Kind, r.Message, Comment(r.Kind, r.Message, r.Comment, r.Item),
                r.Item is null ? null : ChecklistTarget, r.Item?.Id.ToString(), r.Item?.Title))
            .ToList();
    }

    private static string Comment(string kind, string message, string? suggested, DossierChecklistItem? item)
    {
        var text = !string.IsNullOrWhiteSpace(suggested) ? suggested.Trim()
            : kind == Missing && item is not null ? $"Hồ sơ còn thiếu \"{item.Title}\". Đề nghị Ông/Bà bổ sung."
            : message;
        return text.Length <= MaxComment ? text : text[..MaxComment];
    }

    private static string Key(string? s) => string.Join(' ', (s ?? "").Trim().Trim('"', '“', '”', ':', '.').ToLowerInvariant()
        .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static DossierChecklistItem? ByTitle(DossierBundle bundle, string? title)
    {
        var key = Key(title);
        return key.Length == 0 ? null : bundle.Checklist.FirstOrDefault(c => Key(c.Title) == key) ?? Mention(bundle, title);
    }

    // Câu nhắc tới tên mục: chọn mục có tên dài nhất xuất hiện trong câu (tránh mục tên ngắn trùng một phần).
    public static DossierChecklistItem? Mention(DossierBundle bundle, string? text)
    {
        var key = Key(text);
        if (key.Length == 0) return null;
        return bundle.Checklist.Select(c => (Item: c, Title: Key(c.Title)))
            .Where(c => c.Title.Length >= 6 && key.Contains(c.Title)).OrderByDescending(c => c.Title.Length)
            .Select(c => c.Item).FirstOrDefault();
    }

    private static DossierChecklistItem? BySourceFile(DossierBundle bundle, string? source)
    {
        if (string.IsNullOrWhiteSpace(source)) return null;
        var file = bundle.Files.FirstOrDefault(f => f.ChecklistId is not null && source.Contains(f.FileName, StringComparison.OrdinalIgnoreCase));
        return file is null ? Mention(bundle, source) : bundle.Checklist.FirstOrDefault(c => c.Id == file.ChecklistId);
    }
}
