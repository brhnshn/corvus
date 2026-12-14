using Corvus.Api.BackgroundServices;
using Corvus.Api.Data;
using Corvus.Api.Models;
using Corvus.Api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Corvus.Api.Tests;

// Aynı denetim turundaki hatalı yapılandırılmış bir servis, diğer servislerin sonuçlarının kaydedilmesini engellememeli
public class UptimeBatchIsolationTests : IDisposable
{
    private readonly string _tempDbDir;
    private readonly IDbConnectionFactory _dbFactory;

    public UptimeBatchIsolationTests()
    {
        _tempDbDir = Path.Combine(Path.GetTempPath(), "corvus_uptime_batch_test_" + Guid.NewGuid().ToString("N"));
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
    public async Task Invalid_http_service_does_not_discard_other_results_in_the_same_batch()
    {
        var servicesRepo = new ServicesRepository(_dbFactory);
        var bad = await servicesRepo.CreateManualAsync(new CreateServiceRequest(
            Name: "bad-method", Description: null, Url: "https://bad.example.test", Icon: null, Category: null,
            CheckType: "http", IsUptimeEnabled: true, MaxRetries: 0, TimeoutSeconds: 1, HttpMethod: "GE T"));
        var good = await servicesRepo.CreateManualAsync(new CreateServiceRequest(
            Name: "closed-port", Description: null, Url: "tcp://127.0.0.1:1", Icon: null, Category: null,
            CheckType: "tcp", Port: 1, IsUptimeEnabled: true, MaxRetries: 0, TimeoutSeconds: 1));

        var services = new ServiceCollection();
        services.AddSingleton(_dbFactory);
        services.AddScoped<IServicesRepository, ServicesRepository>();
        services.AddScoped<IUptimeRepository, UptimeRepository>();
        services.AddSingleton<ISettingsRepository, SettingsRepository>();
        services.AddSingleton<INotificationService, NullNotificationService>();
        using var provider = services.BuildServiceProvider();

        using var checker = new UptimeCheckerService(provider, NullLogger<UptimeCheckerService>.Instance, new EventBroadcaster(), new FlappingDetector());
        await checker.StartAsync(CancellationToken.None);
        try
        {
            var uptimeRepo = new UptimeRepository(_dbFactory);
            var deadline = DateTime.UtcNow.AddSeconds(15);
            List<UptimeCheck> goodChecks = [];
            List<UptimeCheck> badChecks = [];
            while (DateTime.UtcNow < deadline)
            {
                goodChecks = await uptimeRepo.GetByServiceAsync(good.Id, "24h");
                badChecks = await uptimeRepo.GetByServiceAsync(bad.Id, "24h");
                if (goodChecks.Count > 0 && badChecks.Count > 0) break;
                await Task.Delay(100);
            }

            Assert.NotEmpty(goodChecks);
            var badCheck = Assert.Single(badChecks);
            Assert.Equal("down", badCheck.Status);
            Assert.False(string.IsNullOrWhiteSpace(badCheck.ErrorMessage));
        }
        finally
        {
            await checker.StopAsync(CancellationToken.None);
        }
    }

    private sealed class NullNotificationService : INotificationService
    {
        public Task DispatchServiceAlertAsync(string serviceName, string? url, bool isDown, string? errorMessage, CancellationToken ct = default) => Task.CompletedTask;
        public Task DispatchSslExpiryAlertAsync(string serviceName, string? url, int daysRemaining, string? issuer, CancellationToken ct = default) => Task.CompletedTask;
        public Task DispatchFlappingAlertAsync(string serviceName, string? url, bool isRecovered, int transitionCount, CancellationToken ct = default) => Task.CompletedTask;
        public Task DispatchContainerCrashAlertAsync(string containerName, string containerId, int exitCode, string? errorReason, CancellationToken ct = default) => Task.CompletedTask;
        public Task DispatchContainerAutoHealedAlertAsync(string containerName, string containerId, int exitCode, bool success, string? detailMessage, CancellationToken ct = default) => Task.CompletedTask;
        public Task DispatchMetricThresholdAlertAsync(string ruleName, string targetDescription, string metric, double thresholdValue, double currentValue, bool isResolved, CancellationToken ct = default) => Task.CompletedTask;

        public Task<NotificationResult> TestChannelAsync(string channel, string? webhookUrl, string? botToken, string? chatId, string? smtpHost = null, int? smtpPort = null, string? smtpUser = null, string? smtpPass = null, string? smtpFrom = null, string? smtpFromName = null, string? smtpTo = null, bool? smtpTls = null, CancellationToken ct = default) =>
            Task.FromResult(new NotificationResult(true, "OK"));
    }
}
