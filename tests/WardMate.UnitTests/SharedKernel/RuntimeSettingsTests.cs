using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using WardMate.RuntimeSettings;
using WardMate.Services.AIOCR.Domain;
using WardMate.Services.AIOCR.Infrastructure;
using WardMate.Services.ApplicationWorkflow.Application;
using WardMate.Services.ApplicationWorkflow.Domain;
using WardMate.Services.DocumentForm.Application.Services;
using WardMate.Services.IAM.Infrastructure.Security;

namespace WardMate.UnitTests.SharedKernel;

// SYS-SETTINGS-01: IT_ADMIN sửa các con số hệ thống khi đang chạy.
public sealed class RuntimeSettingsTests
{
    private static IConfiguration Config(Dictionary<string, string?>? values = null) =>
        new ConfigurationBuilder().AddInMemoryCollection(values ?? []).Build();

    private static RuntimeSettingsStore Store(Dictionary<string, int>? overrides = null, Dictionary<string, string?>? config = null)
    {
        var store = new RuntimeSettingsStore(Config(config));
        if (overrides is not null) store.Replace(overrides);
        return store;
    }

    [Fact]
    public void Catalog_keys_are_unique_and_defaults_are_inside_bounds()
    {
        Assert.Equal(SettingCatalog.All.Length, SettingCatalog.All.Select(d => d.Key).Distinct().Count());
        Assert.All(SettingCatalog.All, d =>
        {
            Assert.InRange(d.Default, d.Min, d.Max);
            Assert.Contains(d.Group, new[] { SettingGroups.Ai, SettingGroups.Deadline, SettingGroups.System });
            Assert.False(string.IsNullOrWhiteSpace(d.Label));
        });
        Assert.Equal(2700, SettingCatalog.Find(SettingKeys.DeadlineWorkingMinutes)!.Default); // 45 giờ làm việc
    }

    [Fact]
    public void Value_comes_from_admin_then_old_config_then_default()
    {
        var config = new Dictionary<string, string?> { ["Assistant:DailyCitizenAssistPerUser"] = "5", ["Knowledge:MinScore"] = "0.6",
            ["ReviewDeadline:PauseOnRevision"] = "false", ["Gemini:ReviewTemperature"] = "-1" };
        var store = Store(config: config);
        Assert.Equal(5, store.Get(SettingKeys.AiCitizenAssistPerUser));
        Assert.Equal(60, store.Get(SettingKeys.AiRagMinScore));                 // 0.6 × 100
        Assert.Equal(0, store.Get(SettingKeys.DeadlinePauseOnRevision));         // false → 0
        Assert.Equal(-1, store.Get(SettingKeys.AiReviewTemperature));            // -100 kẹp về -1
        Assert.Equal(30, store.Get(SettingKeys.AiDailyPerUser));                 // mặc định

        store.Replace(new Dictionary<string, int> { [SettingKeys.AiCitizenAssistPerUser] = 9, [SettingKeys.AiDailyTotal] = 5_000_000, ["unknown.key"] = 1 });
        Assert.Equal(9, store.Get(SettingKeys.AiCitizenAssistPerUser));
        Assert.Equal(1_000_000, store.Get(SettingKeys.AiDailyTotal));            // kẹp theo Max
        Assert.Throws<ArgumentException>(() => store.Get("unknown.key"));
    }

    [Fact]
    public void Validation_checks_bounds_and_working_hours_order()
    {
        int Current(string key) => SettingCatalog.Find(key)!.Default;
        Assert.Null(SettingCatalog.Validate(SettingKeys.DeadlineWorkingMinutes, 3600, Current));
        Assert.Contains("phải từ 60 đến 100000", SettingCatalog.Validate(SettingKeys.DeadlineWorkingMinutes, 10, Current));
        Assert.Equal("Giờ bắt đầu làm việc phải nhỏ hơn giờ kết thúc.", SettingCatalog.Validate(SettingKeys.DeadlineDayStartMinute, 990, Current));
        Assert.Equal("Giờ bắt đầu làm việc phải nhỏ hơn giờ kết thúc.", SettingCatalog.Validate(SettingKeys.DeadlineDayEndMinute, 450, Current));
        Assert.Equal("Khóa cấu hình không được hỗ trợ.", SettingCatalog.Validate("db.password", 1, Current));
    }

    [Fact]
    public async Task Poller_reads_admin_values_with_service_key()
    {
        var handler = new FakeAnalytics("""[{"key":"ai.dailyRequestsPerUser","value":12},{"key":"deadline.workingMinutes","value":1800}]""");
        var services = new ServiceCollection();
        services.AddHttpClient(RuntimeSettingsPoller.ClientName, h => h.BaseAddress = new Uri("http://analytics/"))
            .ConfigurePrimaryHttpMessageHandler(() => handler);
        var store = Store();
        var config = Config(new() { ["Analytics:ServiceKey"] = "k" });
        await new RuntimeSettingsPoller(services.BuildServiceProvider().GetRequiredService<IHttpClientFactory>(), store, config).Refresh(default);
        Assert.Equal("/internal/v1/system/settings", handler.Path);
        Assert.Equal("k", handler.Key);
        Assert.Equal(12, store.Get(SettingKeys.AiDailyPerUser));
        Assert.Equal(1800, store.Get(SettingKeys.DeadlineWorkingMinutes));
    }

    [Fact]
    public void Deadline_policy_uses_admin_values_for_new_dossiers()
    {
        var configured = new ReviewDeadlinePolicy { Enabled = true, Holidays = [new DateOnly(2027, 1, 1)] };
        var policy = ReviewDeadlineSettings.Effective(configured, Store(new()
        {
            [SettingKeys.DeadlineWorkingMinutes] = 1800, [SettingKeys.DeadlineDayStartMinute] = 480, [SettingKeys.DeadlineDayEndMinute] = 1020,
            [SettingKeys.DeadlineWorkingDays] = 63, [SettingKeys.DeadlinePauseOnRevision] = 0
        }));
        Assert.Equal((1800, 480, 1020, false), (policy.WorkingMinutes, policy.StartMinute, policy.EndMinute, policy.PauseOnRevision));
        Assert.Equal(6, policy.WorkingDays.Length);                        // Thứ Hai–Thứ Bảy
        Assert.DoesNotContain(DayOfWeek.Sunday, policy.WorkingDays);
        Assert.Equal(configured.Holidays, policy.Holidays);
        Assert.Equal(31, ReviewDeadlineSettings.Mask(new ReviewDeadlinePolicy().WorkingDays));

        // Hai khóa giờ bị lệch (bắt đầu ≥ kết thúc) thì giữ chính sách cấu hình, không chặn gửi hồ sơ.
        var broken = ReviewDeadlineSettings.Effective(configured, Store(new() { [SettingKeys.DeadlineDayStartMinute] = 1000 }));
        Assert.Same(configured, broken);
        Assert.Equal(2700, ReviewDeadlineSettings.Effective(configured, Store()).WorkingMinutes);
    }

    [Fact]
    public void Services_read_limits_from_admin_values()
    {
        var store = Store(new()
        {
            [SettingKeys.AiFormLineAssistPerUser] = 7, [SettingKeys.AiReviewTemperature] = 0, [SettingKeys.AiMaxOutputTokens] = 2048,
            [SettingKeys.FileDocxMaxMb] = 5, [SettingKeys.LoginMaxFailures] = 3
        });
        Assert.Equal(7, AiUsageService.OwnLimit(AiOperations.FormLineAssist, store));
        Assert.Equal(0.0, GeminiAssistant.TemperatureFor(AiOperations.DossierAssist, store));
        Assert.Equal(2048, AiUsageService.MaxOutputTokens(store));

        try
        {
            UploadLimits.Settings = store;
            Assert.Equal(5L * 1024 * 1024, UploadLimits.Docx);
            Assert.Equal(UploadLimits.HardMaxBytes, UploadLimits.Supporting);
        }
        finally { UploadLimits.Settings = null; }

        var throttle = new LoginThrottle(Config(), TimeProvider.System, NullLogger<LoginThrottle>.Instance, store);
        for (var i = 0; i < 3; i++) throttle.Failed("user@x");
        Assert.NotNull(throttle.Blocked("user@x"));
    }

    private sealed class FakeAnalytics(string json) : HttpMessageHandler
    {
        public string? Path, Key;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Path = request.RequestUri!.AbsolutePath;
            Key = request.Headers.TryGetValues("X-Analytics-Key", out var v) ? v.Single() : null;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }
}
