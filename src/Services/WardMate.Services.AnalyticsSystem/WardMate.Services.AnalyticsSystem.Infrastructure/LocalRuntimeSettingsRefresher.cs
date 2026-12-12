using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using WardMate.RuntimeSettings;
using WardMate.Services.AnalyticsSystem.Application;

namespace WardMate.Services.AnalyticsSystem.Infrastructure;

// SYS-SETTINGS-01: AnalyticsSystem giữ bảng system_settings nên đọc thẳng DB thay vì gọi HTTP vào chính nó.
public sealed class LocalRuntimeSettingsRefresher(IServiceScopeFactory scopes, RuntimeSettingsStore store, IConfiguration config) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                store.Replace(await scope.ServiceProvider.GetRequiredService<ISystemAdministration>().OverriddenValues(ct));
            }
            catch (Exception error) when (error is not OperationCanceledException || !ct.IsCancellationRequested) { }
            try { await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(config.GetValue("RuntimeSettings:RefreshSeconds", 30), 5, 3600)), ct); }
            catch (OperationCanceledException) { return; }
        }
    }
}
