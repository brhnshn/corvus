using Corvus.Api.Data;

namespace Corvus.Api.BackgroundServices;

public class MemoryTrimmerBackgroundService : BackgroundService
{
    private readonly IDbConnectionFactory? _dbConnectionFactory;
    private readonly ILogger<MemoryTrimmerBackgroundService> _logger;

    public MemoryTrimmerBackgroundService(
        ILogger<MemoryTrimmerBackgroundService> logger,
        IDbConnectionFactory? dbConnectionFactory = null)
    {
        _logger = logger;
        _dbConnectionFactory = dbConnectionFactory;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("MemoryTrimmerBackgroundService başlatıldı (Periyot: 3dk).");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMinutes(3), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            try
            {
                if (_dbConnectionFactory != null)
                {
                    try
                    {
                        using var conn = _dbConnectionFactory.CreateConnection();
                        using var cmd = conn.CreateCommand();
                        cmd.CommandText = "PRAGMA wal_checkpoint(PASSIVE); PRAGMA shrink_memory;";
                        cmd.ExecuteNonQuery();
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "SQLite bellek kırpma veya checkpoint sırasında geçici hata.");
                    }
                }

            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Bellek kırpma işlemi sırasında hata oluştu.");
            }
        }

        _logger.LogInformation("MemoryTrimmerBackgroundService durduruldu.");
    }
}
