using System.Threading.Channels;
using Corvus.Api.Data;
using Corvus.Api.Models;

namespace Corvus.Api.Services;

public interface IActivityLogService
{
    void Log(string actor, string actionType, string category, string targetResource, string? detailsJson = null, string? ipAddress = null, string? systemId = null);
    Task FlushAsync();
}

public class ActivityLogService : IActivityLogService, IHostedService, IAsyncDisposable
{
    private readonly Channel<(ActivityLogEntry? Item, TaskCompletionSource? Barrier)> _channel;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<ActivityLogService> _logger;
    private long _dropped;
    private long _written;
    public long Dropped => Interlocked.Read(ref _dropped);
    public long Written => Interlocked.Read(ref _written);
    private readonly Task _processingTask;

    public ActivityLogService(IServiceProvider serviceProvider, ILogger<ActivityLogService> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
        // Sıfır bloklama için sınırlandırılmış kanal (BoundedChannel)
        _channel = Channel.CreateBounded<(ActivityLogEntry?, TaskCompletionSource?)>(new BoundedChannelOptions(1000)
        {
            FullMode = BoundedChannelFullMode.Wait, SingleReader = true
        });

        _processingTask = Task.Run(ProcessQueueAsync);
    }

    public void Log(string actor, string actionType, string category, string targetResource, string? detailsJson = null, string? ipAddress = null, string? systemId = null)
    {
        var entry = new ActivityLogEntry
        {
            Id = Guid.NewGuid().ToString(),
            ActorUsername = string.IsNullOrWhiteSpace(actor) ? "system" : actor.Trim(),
            ActionType = actionType.Trim(),
            Category = string.IsNullOrWhiteSpace(category) ? "system" : category.Trim().ToLowerInvariant(),
            TargetResource = targetResource.Trim(),
            DetailsJson = detailsJson,
            IpAddress = ipAddress,
            SystemId = string.IsNullOrWhiteSpace(systemId) ? "local-host" : systemId.Trim(),
            CreatedAt = DateTime.UtcNow
        };

        if (!_channel.Writer.TryWrite((entry, null)))
        {
            long lost = Interlocked.Increment(ref _dropped);
            if (lost == 1 || lost % 100 == 0)
                _logger.LogWarning("Activity queue unavailable. Dropped {Count} events", lost);
        }
    }

    private async Task ProcessQueueAsync()
    {
        var buffer = new List<ActivityLogEntry>(32);
        while (await _channel.Reader.WaitToReadAsync())
        {
            TaskCompletionSource? barrier = null;
            while (buffer.Count < 32 && _channel.Reader.TryRead(out var next))
            {
                if (next.Barrier != null)
                {
                    barrier = next.Barrier;
                    break;
                }
                buffer.Add(next.Item!);
            }

            for (int attempt = 1; buffer.Count > 0; attempt++)
            {
                try
                {
                    using var scope = _serviceProvider.CreateScope();
                    var repo = scope.ServiceProvider.GetRequiredService<IActivityLogRepository>();
                    await repo.InsertBatchAsync(buffer);
                    Interlocked.Add(ref _written, buffer.Count);
                    break;
                }
                catch (Exception ex)
                {
                    if (attempt == 3)
                    {
                        Interlocked.Add(ref _dropped, buffer.Count);
                        _logger.LogError("Activity batch failed ({Type}), dropped {Count} events", ex.GetType().Name, buffer.Count);
                        break;
                    }
                    await Task.Delay(100 * attempt);
                }
            }
            buffer.Clear();
            barrier?.TrySetResult();
        }
    }

    public async Task FlushAsync()
    {
        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try { await _channel.Writer.WriteAsync((null, barrier)); }
        catch (ChannelClosedException) { await _processingTask; return; }
        await barrier.Task;
    }

    public Task StartAsync(CancellationToken ct) => Task.CompletedTask;

    public Task StopAsync(CancellationToken ct)
    {
        _channel.Writer.TryComplete();
        return _processingTask.WaitAsync(ct);
    }

    public async ValueTask DisposeAsync() => await StopAsync(CancellationToken.None);
}
