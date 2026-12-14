using System.Collections.Concurrent;
using Corvus.Api.BackgroundServices;
using Corvus.Api.Data;
using Corvus.Api.Models;
using Corvus.Api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Corvus.Api.Tests;

// Push monitör listesi 25 sn önbelleklenir; önbellek yenilenmeden gelen son sinyal veya silme işlemi
// yanlış "down" alarmına yol açmamalı
public class PushMonitorStaleCacheTests : IDisposable
{
    private readonly string _tempDbDir;
    private readonly IDbConnectionFactory _dbFactory;

    public PushMonitorStaleCacheTests()
    {
        _tempDbDir = Path.Combine(Path.GetTempPath(), "corvus_push_cache_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDbDir);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Database:DataDir"] = _tempDbDir })
            .Build();
        _dbFactory = new DbConnectionFactory(config);
        DatabaseMigrator.Migrate(_dbFactory, NullLogger.Instance);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDbDir)) Directory.Delete(_tempDbDir, recursive: true); } catch { }
    }

    [Fact]
    public async Task Fresh_ping_or_deletion_after_cache_load_does_not_raise_down_alert()
    {
        var pushRepo = new PushMonitorRepository(_dbFactory);
        // 1 dk periyot, 0 dk tolerans: son sinyal ~57 sn önce, yani ~3 sn sonra süre aşılmış sayılır
        string almostOverdue = DateTime.UtcNow.AddSeconds(-57).ToString("o");
        var pinged = new PushMonitor { Id = "pm-pinged", Token = "tok-pinged", Name = "pinged", ExpectedIntervalMinutes = 1, GracePeriodMinutes = 0, LastSeenAt = almostOverdue, Status = "healthy" };
        var deleted = new PushMonitor { Id = "pm-deleted", Token = "tok-deleted", Name = "deleted", ExpectedIntervalMinutes = 1, GracePeriodMinutes = 0, LastSeenAt = almostOverdue, Status = "healthy" };
        await pushRepo.CreateAsync(pinged);
        await pushRepo.CreateAsync(deleted);

        var notifications = new RecordingNotificationService();
        var services = new ServiceCollection();
        services.AddSingleton(_dbFactory);
        services.AddScoped<IServicesRepository, ServicesRepository>();
        services.AddScoped<IUptimeRepository, UptimeRepository>();
        services.AddScoped<IPushMonitorRepository, PushMonitorRepository>();
        services.AddSingleton<ISettingsRepository, SettingsRepository>();
        services.AddSingleton<INotificationService>(notifications);
        using var provider = services.BuildServiceProvider();

        using var checker = new UptimeCheckerService(provider, NullLogger<UptimeCheckerService>.Instance, new EventBroadcaster(), new FlappingDetector());
        await checker.StartAsync(CancellationToken.None);
        try
        {
            // İlk tur önbelleği eski last_seen_at ile doldurur; ardından sinyal gelir ve diğer monitör silinir
            await Task.Delay(TimeSpan.FromSeconds(1));
            await pushRepo.RecordPingAsync("tok-pinged");
            await pushRepo.DeleteAsync("pm-deleted");

            // İkinci tur (~5. sn) önbellekteki eski veriye göre ikisini de süresi aşılmış görür
            await Task.Delay(TimeSpan.FromSeconds(6));
        }
        finally
        {
            await checker.StopAsync(CancellationToken.None);
        }

        Assert.Empty(notifications.ServiceAlerts);
        Assert.Equal("healthy", (await pushRepo.GetByIdAsync("pm-pinged"))!.Status);
    }

    private sealed class RecordingNotificationService : INotificationService
    {
        public ConcurrentQueue<string> ServiceAlerts { get; } = new();

        public Task DispatchServiceAlertAsync(string serviceName, string? url, bool isDown, string? errorMessage, CancellationToken ct = default)
        {
            ServiceAlerts.Enqueue(serviceName);
            return Task.CompletedTask;
        }

        public Task DispatchSslExpiryAlertAsync(string serviceName, string? url, int daysRemaining, string? issuer, CancellationToken ct = default) => Task.CompletedTask;
        public Task DispatchFlappingAlertAsync(string serviceName, string? url, bool isRecovered, int transitionCount, CancellationToken ct = default) => Task.CompletedTask;
        public Task DispatchContainerCrashAlertAsync(string containerName, string containerId, int exitCode, string? errorReason, CancellationToken ct = default) => Task.CompletedTask;
        public Task DispatchContainerAutoHealedAlertAsync(string containerName, string containerId, int exitCode, bool success, string? detailMessage, CancellationToken ct = default) => Task.CompletedTask;
        public Task DispatchMetricThresholdAlertAsync(string ruleName, string targetDescription, string metric, double thresholdValue, double currentValue, bool isResolved, CancellationToken ct = default) => Task.CompletedTask;

        public Task<NotificationResult> TestChannelAsync(string channel, string? webhookUrl, string? botToken, string? chatId, string? smtpHost = null, int? smtpPort = null, string? smtpUser = null, string? smtpPass = null, string? smtpFrom = null, string? smtpFromName = null, string? smtpTo = null, bool? smtpTls = null, CancellationToken ct = default) =>
            Task.FromResult(new NotificationResult(true, "OK"));
    }
}
