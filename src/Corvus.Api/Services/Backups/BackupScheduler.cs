namespace Corvus.Api.Services.Backups;

public sealed class BackupScheduler(HubBackups backups, IServiceScopeFactory scopes,
    ILogger<BackupScheduler> logger) : BackgroundService
{
    internal static bool Due(BackupView view, DateTime now) => view.Enabled && view.Pending == null &&
        view.Policy.IntervalHours > 0 && !view.Items.Any(x => !x.Recovery &&
            x.CreatedUtc > now.AddHours(-view.Policy.IntervalHours));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!backups.Enabled) return;
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            if (!backups.Gate.Wait(0)) continue;
            try
            {
                using var scope = scopes.CreateScope();
                if (scope.ServiceProvider.GetRequiredService<IAuthService>().IsAuthEnabled && Due(backups.View(), DateTime.UtcNow))
                {
                    var item = backups.Capture();
                    logger.LogInformation("Hub automatic backup {Snapshot} completed.", item.Id);
                }
            }
            catch (Exception ex) { logger.LogError("Hub automatic backup failed ({Error}).", ex.GetType().Name); }
            finally { backups.Gate.Release(); }
        }
    }
}
