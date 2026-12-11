using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using WardMate.Services.AIOCR.Application;

namespace WardMate.Services.AIOCR.Infrastructure;

// AI-CITIZEN-PRECHECK-01: kết quả AI hỗ trợ giữ trong bộ nhớ của replica (không ghi DB, mất khi khởi động lại).
// Khóa gồm dấu vân tay nội dung tệp, nên tệp đổi là khóa đổi. Quyền truy cập luôn được kiểm tra lại trước khi tra cache.
public sealed class AssistResultCache
{
    public static readonly TimeSpan Ttl = TimeSpan.FromHours(24);
    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = 2_000 });

    public bool TryGet<T>(string key, out T value) where T : class
    {
        if (cache.TryGetValue(key, out var found) && found is T typed) { value = typed; return true; }
        value = null!; return false;
    }

    public void Set<T>(string key, T value, TimeSpan? ttl = null) where T : class =>
        cache.Set(key, value, new MemoryCacheEntryOptions { Size = 1, AbsoluteExpirationRelativeToNow = ttl ?? Ttl });

    public static string VerifyKey(Guid documentId, Guid checklistId, string expectedType, string? requirement, byte[] bytes) =>
        "verify|" + documentId + "|" + checklistId + "|" + Hash(Encoding.UTF8.GetBytes(expectedType + "\n" + requirement)) + "|" + Hash(bytes);

    /// <summary>Dấu vân tay của một lần rà soát: trạng thái, lựa chọn, danh mục và nội dung từng tệp (kể cả tệp bị bỏ qua).</summary>
    public static string CitizenKey(DossierBundle bundle, DossierAssistOptions options)
    {
        var text = new StringBuilder("citizen|").Append(bundle.ApplicationId).Append('|').Append(bundle.ApplicationStatus)
            .Append('|').Append(options.IncludeSubmissions).Append('|').Append(options.IncludeSupportingDocuments).Append('|').Append(bundle.ProcedureTitle);
        foreach (var c in bundle.Checklist) text.Append("\nC|").Append(c.Id).Append('|').Append(c.Title).Append('|').Append(c.IsRequired).Append('|').Append(c.Requirement);
        foreach (var f in bundle.Files)
            text.Append("\nF|").Append(f.Kind).Append('|').Append(f.Id).Append('|').Append(f.ChecklistId).Append('|').Append(f.FileName).Append('|')
                .Append(f.SkipReason).Append('|').Append(f.Bytes is not null ? Hash(f.Bytes) : f.Text is not null ? Hash(Encoding.UTF8.GetBytes(f.Text)) : "");
        return "citizen|" + bundle.ApplicationId + "|" + Hash(Encoding.UTF8.GetBytes(text.ToString()));
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}
