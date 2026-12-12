using WardMate.RuntimeSettings;

namespace WardMate.Services.DocumentForm.Application.Services;

// SYS-SETTINGS-01: dung lượng tệp do IT_ADMIN đặt, không vượt trần cứng 20 MB (giới hạn request của API và ingress).
// Settings được gán một lần lúc khởi động (Program.cs); chưa gán (unit test) thì dùng trần cứng như trước.
public static class UploadLimits
{
    public const long HardMaxBytes = 20 * 1024 * 1024;
    public static IRuntimeSettings? Settings { get; set; }
    public static long Docx => Bytes(SettingKeys.FileDocxMaxMb);
    public static long Supporting => Bytes(SettingKeys.FileSupportingMaxMb);
    private static long Bytes(string key) => Settings is null ? HardMaxBytes : Math.Min(HardMaxBytes, Settings.Get(key) * 1024L * 1024);
}
