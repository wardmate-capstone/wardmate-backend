using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace WardMate.RuntimeSettings;

public interface IRuntimeSettings
{
    /// <summary>Giá trị hiện hành: giá trị IT_ADMIN đã đặt → khóa cấu hình cũ → mặc định trong danh mục; luôn kẹp trong [Min, Max].</summary>
    int Get(string key);
}

public sealed class RuntimeSettingsStore(IConfiguration config) : IRuntimeSettings
{
    private volatile IReadOnlyDictionary<string, int> values = new Dictionary<string, int>();

    public int Get(string key)
    {
        var d = SettingCatalog.Find(key) ?? throw new ArgumentException("Unknown runtime setting " + key, nameof(key));
        return Math.Clamp(values.TryGetValue(key, out var v) ? v : Fallback(d, config), d.Min, d.Max);
    }

    public static int Fallback(SettingDefinition d, IConfiguration config)
    {
        if (d.LegacyKey is null || config[d.LegacyKey] is not { Length: > 0 } raw) return d.Default;
        if (d.LegacyScale == 1)
            return bool.TryParse(raw, out var flag) ? (flag ? 1 : 0) : int.TryParse(raw, out var whole) ? whole : d.Default;
        return double.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number)
            ? (int)Math.Round(number * d.LegacyScale) : d.Default;
    }

    public void Replace(IReadOnlyDictionary<string, int> latest) =>
        values = latest.Where(x => SettingCatalog.Find(x.Key) is not null).ToDictionary(x => x.Key, x => x.Value);
}

public sealed record RuntimeSettingValue(string Key, int Value);

// Đọc định kỳ giá trị IT_ADMIN đã đặt từ AnalyticsSystem. Lỗi mạng giữ giá trị cũ; chưa cấu hình thì chỉ dùng cấu hình cũ/mặc định.
public sealed class RuntimeSettingsPoller(IHttpClientFactory factory, RuntimeSettingsStore store, IConfiguration config,
    Microsoft.Extensions.Logging.ILogger<RuntimeSettingsPoller>? logger = null) : BackgroundService
{
    public const string ClientName = "runtime-settings";
    // SYS-SETTINGS-01: ghi cảnh báo khi bắt đầu đọc lỗi và một dòng khi đọc lại được, không ghi lặp mỗi 30 giây.
    private bool failing;
    private void Failed(string reason)
    {
        if (!failing) Microsoft.Extensions.Logging.LoggerExtensions.LogWarning(logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<RuntimeSettingsPoller>.Instance,
            "Runtime settings not refreshed: {Reason}. Keeping the last known values.", reason);
        failing = true;
    }
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await Refresh(ct); } catch (Exception error) when (error is not OperationCanceledException || !ct.IsCancellationRequested) { Failed(error.GetType().Name); }
            try { await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(config.GetValue("RuntimeSettings:RefreshSeconds", 30), 5, 3600)), ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    public async Task Refresh(CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "internal/v1/system/settings");
        request.Headers.Add("X-Analytics-Key", config["Analytics:ServiceKey"] ?? "");
        using var response = await factory.CreateClient(ClientName).SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) { Failed("HTTP " + (int)response.StatusCode); return; }
        var rows = await response.Content.ReadFromJsonAsync<RuntimeSettingValue[]>(ct) ?? [];
        store.Replace(rows.Where(r => r.Key is not null).GroupBy(r => r.Key).ToDictionary(g => g.Key, g => g.Last().Value));
        if (failing && logger is not null) Microsoft.Extensions.Logging.LoggerExtensions.LogInformation(logger, "Runtime settings refreshed again ({Count} overrides).", rows.Length);
        failing = false;
    }
}

public static class RuntimeSettingsRegistration
{
    /// <summary>Đăng ký IRuntimeSettings. Khi có RuntimeSettings:BaseUrl (AnalyticsSystem) và Analytics:ServiceKey thì đọc định kỳ giá trị IT_ADMIN đã đặt.</summary>
    public static IServiceCollection AddRuntimeSettings(this IServiceCollection services, IConfiguration config)
    {
        services.AddSingleton<RuntimeSettingsStore>();
        services.AddSingleton<IRuntimeSettings>(sp => sp.GetRequiredService<RuntimeSettingsStore>());
        if (Uri.TryCreate(config["RuntimeSettings:BaseUrl"], UriKind.Absolute, out var root) && root.Scheme is "http" or "https"
            && !string.IsNullOrWhiteSpace(config["Analytics:ServiceKey"]))
        {
            services.AddHttpClient(RuntimeSettingsPoller.ClientName, http =>
            {
                http.BaseAddress = new Uri(root.ToString().TrimEnd('/') + "/");
                http.Timeout = TimeSpan.FromSeconds(10);
                http.MaxResponseContentBufferSize = 256 * 1024;
            }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
            services.AddHostedService<RuntimeSettingsPoller>();
        }
        return services;
    }
}
