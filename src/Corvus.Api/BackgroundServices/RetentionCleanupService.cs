using Corvus.Api.Data;
using Dapper;

namespace Corvus.Api.BackgroundServices;

public class RetentionCleanupService : BackgroundService
{
    private readonly IServiceProvider _services;
    private readonly ILogger<RetentionCleanupService> _logger;

    public RetentionCleanupService(IServiceProvider services, ILogger<RetentionCleanupService> logger)
    {
        _services = services;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("RetentionCleanupService başlatıldı.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _services.CreateScope();
                var settingsRepo = scope.ServiceProvider.GetRequiredService<ISettingsRepository>();
                var metricsRepo = scope.ServiceProvider.GetRequiredService<IMetricsRepository>();
                var uptimeRepo = scope.ServiceProvider.GetRequiredService<IUptimeRepository>();
                var sessionRepo = scope.ServiceProvider.GetService<ISessionRepository>();
                var dbFactory = scope.ServiceProvider.GetService<IDbConnectionFactory>();

                if (dbFactory != null)
                {
                    using var conn = dbFactory.CreateConnection();
                    await conn.ExecuteAsync("DELETE FROM services WHERE source = 'docker' AND missing_since < @cutoff",
                        new { cutoff = DateTime.UtcNow.AddDays(-1).ToString("o") });
                }

                // 1. Veritabanındaki ayarı oku (yoksa ortam değişkeni veya varsayılan 30)
                int retentionDays = 30;
                string? rawDays = await settingsRepo.GetAsync("retention_days");
                if (!string.IsNullOrWhiteSpace(rawDays) && int.TryParse(rawDays, out int parsed))
                {
                    retentionDays = parsed;
                }
                else
                {
                    string? envRetention = Environment.GetEnvironmentVariable("CORVUS_METRICS_RETENTION_DAYS");
                    if (int.TryParse(envRetention, out int envVal)) retentionDays = envVal;
                }

                // Saatlik metrik ve günlük uptime agregasyonlarını her döngüde çalıştır (Sınırsız modda bile uzun vadeli grafikler akıcı kalsın)
                await uptimeRepo.AggregateDailyStatsAsync();
                await metricsRepo.AggregateHourlyMetricsAsync();

                // 2. 0 veya negatif ise Sınırsız mod — temizleme yapma
                if (retentionDays > 0)
                {
                    _logger.LogInformation("Eski metrik ve uptime kayıtları temizleniyor ({Days} gün)...", retentionDays);
                    await metricsRepo.CleanupOldRawMetricsAsync(7);
                    await metricsRepo.CleanupOldHourlyMetricsAsync(Math.Max(retentionDays, 365));
                    await uptimeRepo.CleanupOldAsync(retentionDays);

                    if (sessionRepo != null)
                    {
                        try
                        {
                            await sessionRepo.CleanupExpiredSessionsAsync();
                        }
                        catch (Exception ex)
                        {
                            _logger.LogDebug(ex, "Süresi dolmuş oturumlar temizlenirken geçici hata.");
                        }
                    }

                    var activityRepo = scope.ServiceProvider.GetService<IActivityLogRepository>();
                    if (activityRepo != null)
                    {
                        try
                        {
                            await activityRepo.CleanupOldLogsAsync(retentionDays);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogDebug(ex, "Eski activity log kayıtları temizlenirken geçici hata.");
                        }
                    }

                    // Reuse freed SQLite pages without a full rewrite at every startup.
                    if (dbFactory != null)
                    {
                        try
                        {
                            using var conn = dbFactory.CreateConnection();
                            await conn.ExecuteAsync("DELETE FROM backup_events WHERE received_at < @cutoff",
                                new { cutoff = DateTime.UtcNow.AddDays(-retentionDays).ToString("o") });
                            using var cmd = conn.CreateCommand();
                            cmd.CommandText = "PRAGMA optimize;";
                            cmd.ExecuteNonQuery();
                        }
                        catch (Exception ex)
                        {
                            _logger.LogDebug(ex, "SQLite bakım sırasında geçici durum.");
                        }
                    }

                    _logger.LogInformation("Eski kayıtların temizliği tamamlandı.");

                }
                else
                {
                    _logger.LogInformation("Veri saklama süresi 'Sınırsız' (0) olarak ayarlı. Temizlik adımı atlandı.");
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Retention temizliği sırasında hata oluştu.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromHours(24), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        _logger.LogInformation("RetentionCleanupService durduruldu.");
    }
}
