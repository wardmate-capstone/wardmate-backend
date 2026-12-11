using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using WardMate.Services.AIOCR.Application;

namespace WardMate.Services.AIOCR.Infrastructure;

// AI-FORM-LINE-01: tách mẫu tờ khai DOCX thành các dòng (mỗi đoạn văn có chữ, kể cả trong bảng) kèm w14:paraId,
// rồi tìm dòng người dân đang hỏi: ưu tiên paraId, không có/không khớp thì so chữ.
public static partial class FormTemplateLines
{
    public const int MaxLines = 3000;
    public const int ContextLines = 3;

    public static TemplateLine[]? Extract(byte[] bytes)
    {
        if (bytes.Length < 4 || bytes[0] != 0x50 || bytes[1] != 0x4B || bytes[2] != 3 || bytes[3] != 4) return null;
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var document = WordprocessingDocument.Open(stream, false);
            if (document.MainDocumentPart?.Document?.Body is not { } body) return null;
            var lines = new List<TemplateLine>();
            foreach (var paragraph in body.Descendants<Paragraph>())
            {
                if (lines.Count >= MaxLines) break;
                var text = Regex.Replace(paragraph.InnerText, @"\s+", " ").Trim();
                if (text.Length == 0) continue;
                var paraId = paragraph.ParagraphId?.Value;
                lines.Add(new(lines.Count, string.IsNullOrWhiteSpace(paraId) ? null : paraId.Trim(), text.Length > 1000 ? text[..1000] : text));
            }
            return lines.ToArray();
        }
        catch (Exception error) when (error is OpenXmlPackageException or InvalidDataException or FileFormatException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Bỏ dấu chấm/gạch điền chỗ trống, gộp khoảng trắng, chữ thường.</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var cleaned = FillMarks().Replace(text, " ");
        return Regex.Replace(cleaned, @"\s+", " ").Trim().TrimEnd(':', ' ').ToLowerInvariant();
    }

    /// <summary>Phần nhãn trước dấu ":" đầu tiên (đã chuẩn hóa); cả dòng nếu không có ":".</summary>
    public static string Label(string? text)
    {
        var normalized = Normalize(text);
        var colon = (text ?? "").IndexOf(':');
        return colon > 0 ? Normalize(text![..colon]) : normalized;
    }

    /// <summary>Chỉ số dòng mẫu khớp; null khi không khớp được.</summary>
    public static int? Match(IReadOnlyList<TemplateLine> lines, string? lineKey, string lineText)
    {
        if (!string.IsNullOrWhiteSpace(lineKey))
        {
            var byId = lines.Where(l => string.Equals(l.ParaId, lineKey.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
            if (byId.Length == 1) return byId[0].Index;
        }
        var wanted = Normalize(lineText);
        if (wanted.Length == 0) return null;
        var exact = lines.FirstOrDefault(l => Normalize(l.Text) == wanted);
        if (exact is not null) return exact.Index;
        var label = Label(lineText);
        if (label.Length >= 3 && lineText.Contains(':'))
        {
            var byLabel = lines.FirstOrDefault(l => l.Text.Contains(':') && Label(l.Text) == label);
            if (byLabel is not null) return byLabel.Index;
        }
        // Dòng người dân đã điền thêm phía sau nhãn: dòng mẫu dài nhất là tiền tố của dòng đang hỏi.
        return lines.Select(l => (l.Index, Text: Normalize(l.Text))).Where(l => l.Text.Length >= 4 && wanted.StartsWith(l.Text, StringComparison.Ordinal))
            .OrderByDescending(l => l.Text.Length).Select(l => (int?)l.Index).FirstOrDefault();
    }

    /// <summary>Tiêu đề mục gần nhất phía trước (dòng viết hoa toàn bộ hoặc đánh số La Mã/chữ số) và tối đa 3 dòng trước/sau.</summary>
    public static (string? Section, string[] Before, string[] After) Around(IReadOnlyList<TemplateLine> lines, int index)
    {
        string? section = null;
        for (var i = index - 1; i >= 0; i--)
            if (IsHeading(lines[i].Text)) { section = lines[i].Text; break; }
        var before = lines.Skip(Math.Max(0, index - ContextLines)).Take(Math.Min(ContextLines, index)).Select(l => Clip(l.Text)).ToArray();
        var after = lines.Skip(index + 1).Take(ContextLines).Select(l => Clip(l.Text)).ToArray();
        return (section is null ? null : Clip(section), before, after);
    }

    private static bool IsHeading(string text)
    {
        if (text.Length > 150) return false;
        var letters = text.Where(char.IsLetter).ToArray();
        return letters.Length >= 3 && letters.All(char.IsUpper) || HeadingNumber().IsMatch(text);
    }

    private static string Clip(string text) => text.Length > 300 ? text[..300] : text;

    [GeneratedRegex(@"[\.…_·]{2,}|…|-{3,}|–{2,}")]
    private static partial Regex FillMarks();
    [GeneratedRegex(@"^(?:[IVXLC]+|[A-Z])\s*[\.\)]\s+\S")]
    private static partial Regex HeadingNumber();
}
