using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WardMate.RuntimeSettings;
using WardMate.Services.AnalyticsSystem.Domain;
using WardMate.Services.AnalyticsSystem.Infrastructure;

namespace WardMate.UnitTests.Analytics;

// SYS-SETTINGS-01 (sửa 16/12/2026): ràng buộc DB cũ "Value BETWEEN 1 AND 366" chặn 0, -1, 3240… → PUT trả 500.
public sealed class SystemSettingStorageTests
{
    [Fact]
    public void Database_check_accepts_min_max_and_default_of_every_catalog_key()
    {
        using var db = new AnalyticsDbContext(new DbContextOptionsBuilder<AnalyticsDbContext>().UseNpgsql("Host=unused").Options);
        var model = db.GetService<IDesignTimeModel>().Model;
        var check = model.FindEntityType(typeof(SystemSetting))!.GetCheckConstraints().Single(c => c.ModelName == "ck_system_setting_value");
        var range = Regex.Match(check.Sql, @"BETWEEN\s+(-?\d+)\s+AND\s+(-?\d+)");
        Assert.True(range.Success, check.Sql);
        var (low, high) = (int.Parse(range.Groups[1].Value), int.Parse(range.Groups[2].Value));

        Assert.All(SettingCatalog.All, d =>
        {
            Assert.InRange(d.Min, low, high);
            Assert.InRange(d.Max, low, high);
            Assert.InRange(d.Default, low, high);
        });
        // Các giá trị FE báo lỗi 500 ngày 15/12/2026.
        Assert.All(new[] { 0, -1, 480, 990, 3240 }, v => Assert.InRange(v, low, high));
    }

    [Fact]
    public async Task Poller_warns_once_on_failure_and_keeps_last_values()
    {
        var handler = new Analytics();
        var services = new ServiceCollection();
        services.AddHttpClient(RuntimeSettingsPoller.ClientName, h => h.BaseAddress = new Uri("http://analytics/"))
            .ConfigurePrimaryHttpMessageHandler(() => handler);
        var factory = services.BuildServiceProvider().GetRequiredService<IHttpClientFactory>();
        var store = new RuntimeSettingsStore(new ConfigurationBuilder().Build());
        var logger = new ListLogger();
        var poller = new RuntimeSettingsPoller(factory, store,
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Analytics:ServiceKey"] = "k" }).Build(), logger);

        await poller.Refresh(default);
        Assert.Equal(1800, store.Get(SettingKeys.DeadlineWorkingMinutes));

        handler.Status = HttpStatusCode.InternalServerError;
        await poller.Refresh(default);
        await poller.Refresh(default);
        Assert.Equal(1800, store.Get(SettingKeys.DeadlineWorkingMinutes));        // giữ giá trị lần đọc trước
        Assert.Single(logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("HTTP 500"));

        handler.Status = HttpStatusCode.OK;
        await poller.Refresh(default);
        Assert.Single(logger.Entries, e => e.Level == LogLevel.Information);
    }

    private sealed class Analytics : HttpMessageHandler
    {
        public HttpStatusCode Status = HttpStatusCode.OK;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(Status)
            {
                Content = new StringContent("""[{"key":"deadline.workingMinutes","value":1800}]""", Encoding.UTF8, "application/json")
            });
    }

    private sealed class ListLogger : ILogger<RuntimeSettingsPoller>
    {
        public readonly List<(LogLevel Level, string Message)> Entries = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error, Func<TState, Exception?, string> formatter) =>
            Entries.Add((level, formatter(state, error)));
    }
}
