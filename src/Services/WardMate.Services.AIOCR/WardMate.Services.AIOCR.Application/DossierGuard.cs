using System.Text.RegularExpressions;

namespace WardMate.Services.AIOCR.Application;

// AI-DOSSIER-GUARD-01: kiểm tra cứng sau AI, không phụ thuộc mô hình. Một tệp DOCX gắn vào mục giấy tờ (không có mẫu tờ khai)
// mà nội dung giống tờ khai của hồ sơ thì là sai loại giấy tờ: không được dùng làm nguồn đối chiếu, không được ra kết luận "không thấy vấn đề".
public sealed record FormCopy(DossierFile File, string ChecklistTitle, string SubmissionName);

public static partial class DossierGuard
{
    public const double SimilarLabels = 0.8;
    public const int MinLabels = 5;

    public static FormCopy[] FormCopies(DossierBundle bundle)
    {
        var formItems = bundle.Checklist.Where(c => c.IsFormItem).Select(c => c.Id).ToHashSet();
        var titles = bundle.Checklist.ToDictionary(c => c.Id, c => c.Title);
        var submissions = bundle.Files.Where(f => f.Kind == "SUBMISSION" && f.SkipReason is null && f.Text is not null)
            .Select(f => (File: f, Labels: Labels(f.Text!), Number: FormNumber(f.Text!))).ToArray();
        if (submissions.Length == 0) return [];
        var copies = new List<FormCopy>();
        foreach (var file in bundle.Files.Where(f => f.Kind != "SUBMISSION" && f.SkipReason is null && f.Text is not null
            && f.ChecklistId is Guid id && !formItems.Contains(id)))
        {
            var labels = Labels(file.Text!); var number = FormNumber(file.Text!);
            var same = submissions.FirstOrDefault(s => (number is not null && number == s.Number) || Overlap(labels, s.Labels) >= SimilarLabels);
            if (same.File is not null)
                copies.Add(new(file, titles.GetValueOrDefault(file.ChecklistId!.Value) ?? file.ChecklistTitle ?? "", same.File.FileName));
        }
        return copies.ToArray();
    }

    // Cán bộ: thêm issue sai loại, bỏ trích/đối chiếu lấy từ tệp đó, đổi "thiếu" thành "sai loại" khi mục đã có tệp.
    public static DossierModelReview Apply(DossierBundle bundle, DossierModelReview review)
    {
        var copies = FormCopies(bundle);
        var wrongType = review.MissingItems.Where(m => ItemWithFile(bundle, m) is not null).ToArray();
        var issues = review.Issues
            .Concat(copies.Select(c => $"Tệp \"{c.File.FileName}\" ở mục \"{c.ChecklistTitle}\" có nội dung giống tờ khai \"{c.SubmissionName}\", cần kiểm tra lại loại giấy tờ."))
            .Concat(wrongType.Select(m => $"Mục \"{ItemWithFile(bundle, m)!.Title}\" đã có tệp nhưng AI không thấy đúng loại giấy tờ yêu cầu, cần xem lại tệp."))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var result = review with
        {
            Issues = issues,
            MissingItems = review.MissingItems.Except(wrongType).ToArray(),
            ExtractedFields = review.ExtractedFields.Where(f => !FromCopy(f.Source, copies)).ToArray(),
            CrossChecks = review.CrossChecks.Where(c => !FromCopy(c.SourceDocument, copies)).ToArray()
        };
        if (copies.Length > 0 || wrongType.Length > 0) result = result with { OverallAssessment = DossierAssessments.NeedsAttention };
        if (result.OverallAssessment == DossierAssessments.NoIssuesFound
            && (result.Issues.Length > 0 || result.MissingItems.Length > 0 || result.CrossChecks.Any(c => c.Result == CrossCheckResults.Mismatch)))
            result = result with { OverallAssessment = DossierAssessments.NeedsAttention };
        return result;
    }

    public static bool FromCopy(string? source, IEnumerable<FormCopy> copies) =>
        !string.IsNullOrWhiteSpace(source) && copies.Any(c => source.Contains(c.File.FileName, StringComparison.OrdinalIgnoreCase));

    // Mục mà AI gọi là "thiếu" nhưng thực tế đã có tệp được phân tích.
    public static DossierChecklistItem? ItemWithFile(DossierBundle bundle, string? missing)
    {
        var key = Key(missing);
        if (key.Length == 0) return null;
        return bundle.Checklist.FirstOrDefault(c => Key(c.Title) is { Length: >= 6 } title && (key == title || key.Contains(title))
            && bundle.Files.Any(f => f.ChecklistId == c.Id && f.SkipReason is null));
    }

    public static HashSet<string> Labels(string text)
    {
        var labels = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in text.Split('\n'))
        {
            var colon = raw.IndexOf(':');
            var label = Key(Fill().Replace(colon >= 3 ? raw[..colon] : raw, " "));
            if (label.Length is >= 4 and <= 200) labels.Add(label);
        }
        return labels;
    }

    public static double Overlap(HashSet<string> a, HashSet<string> b)
    {
        var smaller = Math.Min(a.Count, b.Count);
        return smaller < MinLabels ? 0 : (double)a.Count(b.Contains) / smaller;
    }

    public static string? FormNumber(string text) =>
        Number().Match(text) is { Success: true } m ? Regex.Replace(m.Groups[1].Value, @"\s+", "").ToUpperInvariant() : null;

    private static string Key(string? value) =>
        Regex.Replace((value ?? "").Trim().Trim(':', '.', '-', ' ').ToLowerInvariant(), @"\s+", " ");

    [GeneratedRegex(@"[\.…_·]{2,}|…|-{3,}|–{2,}")]
    private static partial Regex Fill();

    [GeneratedRegex(@"mẫu\s*(?:số)?\s*:?\s*(\d{1,3}[a-z]?\s*/\s*[\p{L}\-]{1,12})", RegexOptions.IgnoreCase)]
    private static partial Regex Number();
}
