using Corvus.Api.Data;
using Corvus.Api.Services;

namespace Corvus.Api.BackgroundServices;

public sealed class AutomationWorker(AutomationStore store, IServiceScopeFactory scopes, ILogger<AutomationWorker> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await Parallel.ForEachAsync(store.Due(AutomationRunner.Now),
                    new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = stoppingToken },
                    async (task, ct) =>
                    {
                        using var scope = scopes.CreateScope();
                        await scope.ServiceProvider.GetRequiredService<AutomationRunner>().Run(task, null, ct);
                    });
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogError(ex, "Automation scheduler cycle failed");
            }
        }
    }
}
