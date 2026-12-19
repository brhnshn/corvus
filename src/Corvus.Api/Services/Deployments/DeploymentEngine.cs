using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;
using Corvus.Api.Data;
using Corvus.Api.Models;
using Corvus.Api.Models.Deployments;

namespace Corvus.Api.Services.Deployments;

public partial class DeploymentEngine : IDeploymentEngine
{
    private readonly IDockerHttpClient _dockerClient;
    private readonly IDeploymentRepository _deploymentRepo;
    private readonly IDeploymentLockManager _lockManager;
    private readonly IEventBroadcaster _eventBroadcaster;
    private readonly ILogger<DeploymentEngine> _logger;

    // Aktif akış kanalları (deploymentId -> list of client channels)
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, Channel<DeploymentStreamMessage>>> _streamSubscribers = new();
    
    // deploymentId -> TaskCompletionSource (wait=true veya senkron bekleyen istekler için)
    private readonly ConcurrentDictionary<string, TaskCompletionSource<DeploymentRecord>> _completionSources = new();

    public DeploymentEngine(
        IDockerHttpClient dockerClient,
        IDeploymentRepository deploymentRepo,
        IDeploymentLockManager lockManager,
        IEventBroadcaster eventBroadcaster,
        ILogger<DeploymentEngine> logger)
    {
        _dockerClient = dockerClient;
        _deploymentRepo = deploymentRepo;
        _lockManager = lockManager;
        _eventBroadcaster = eventBroadcaster;
        _logger = logger;
    }

    public async Task<DeploymentRecord> StartDeploymentAsync(
        string containerId,
        string triggerType,
        string triggeredBy,
        bool pullLatest = true,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(containerId))
        {
            throw new ArgumentException("Konteyner ID boş olamaz.", nameof(containerId));
        }

        // 1. Konteyneri incele ve doğrula
        var inspect = await _dockerClient.InspectContainerAsync(containerId, cancellationToken);
        if (inspect == null)
        {
            throw new KeyNotFoundException($"Konteyner bulunamadı: {containerId}");
        }

        string originalName = (inspect.Name ?? "").TrimStart('/');
        if (string.IsNullOrWhiteSpace(inspect.Id) || string.IsNullOrWhiteSpace(originalName))
            throw new InvalidOperationException("Konteyner kimliği doğrulanamadı.");
        containerId = inspect.Id;
        string imageName = inspect.Config?.Image ?? inspect.Image ?? string.Empty;
        if (string.IsNullOrWhiteSpace(imageName))
        {
            throw new InvalidOperationException($"Konteyner ({containerId}) için imaj bilgisi çözülemedi.");
        }

        // Corvus Öz-Koruma Kuralı (Self-Preservation Guard - 502 Bad Gateway Önleme)
        if (IsSelfContainer(inspect, containerId, originalName))
        {
            throw new InvalidOperationException(
                "Corvus kendi konteynerini panel içerisinden canlı olarak durdurup yeniden oluşturamaz. " +
                "Bu işlem çalışan API sunucusunu durduracağı için '502 Bad Gateway' kesintisine yol açar. " +
                "Corvus sürümünü güncellemek için lütfen harici CI/CD Webhook veya docker compose komutunu kullanınız.");
        }

        // 2. Kilit denemesi (Fail-Fast 409)
        if (!_lockManager.TryAcquireLock(containerId, out var lockReleaser))
        {
            throw new InvalidOperationException($"Bu konteyner ({originalName}) için şu anda aktif bir dağıtım işlemi yürütülüyor.");
        }

        string deploymentId = $"dep_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}_{Guid.NewGuid().ToString("N")[..6]}";


        var record = new DeploymentRecord
        {
            Id = deploymentId,
            TargetType = "container",
            TargetId = containerId,
            TargetName = originalName,
            TriggerType = triggerType,
            TriggeredBy = triggeredBy,
            Status = "pending",
            CurrentStep = "queued",
            ImageName = imageName,
            OldDigest = inspect.Image,
            CreatedAt = DateTime.UtcNow.ToString("o")
        };

        IDisposable? nameLock = null;
        try
        {
            if (!_lockManager.TryAcquireLock($"name:{originalName}", out nameLock))
                throw new InvalidOperationException("Bu ad için dağıtım zaten etkin.");
            await QueueAsync(record, () => ExecutePipelineAsync(record, inspect, pullLatest), lockReleaser, nameLock);
            return record;
        }
        catch
        {
            nameLock?.Dispose();
            lockReleaser.Dispose();
            throw;
        }
    }

    private async Task QueueAsync(DeploymentRecord record, Func<Task> execute, params IDisposable[] leases)
    {
        var started = new DeploymentStartedGlobalPayload(record.Id, record.TargetId, record.TargetName,
            record.TriggerType, record.TriggeredBy, record.ImageName);
        string payload = JsonSerializer.Serialize(started, CorvusJsonSerializerContext.Default.DeploymentStartedGlobalPayload);
        var completion = new TaskCompletionSource<DeploymentRecord>(TaskCreationOptions.RunContinuationsAsynchronously);
        await _admission.WaitAsync();
        try
        {
            if (_closing) throw new InvalidOperationException("Sunucu kapanıyor.");
            await _deploymentRepo.CreateAsync(record);
            _completionSources[record.Id] = completion;
        }
        finally { _admission.Release(); }
        DispatchGlobalEvent("deployment_started", payload);
        _ = Task.Run(async () =>
        {
            Exception? failure = null;
            try
            {
                await execute();
            }
            catch (Exception ex)
            {
                failure = ex;
                _logger.LogError(ex, "Dağıtım kaydı tamamlanamadı: {DeploymentId}", record.Id);
            }
            finally
            {
                foreach (var lease in leases) lease.Dispose();
                if (failure == null) completion.TrySetResult(record);
                else completion.TrySetException(failure);
                _completionSources.TryRemove(record.Id, out _);
            }
        });
    }

    public async Task WaitForCompletionAsync(string deploymentId, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        if (_completionSources.TryGetValue(deploymentId, out var tcs))
        {
            await tcs.Task.WaitAsync(timeout, cancellationToken);
        }
        else
        {
            // Belki zaten tamamlandı, DB'den kontrol et
            var existing = await _deploymentRepo.GetByIdAsync(deploymentId);
            if (existing != null && (existing.Status == "success" || existing.Status == "failed" || existing.Status == "rolled_back"))
            {
                return;
            }
            throw new KeyNotFoundException($"Aktif dağıtım bulunamadı: {deploymentId}");
        }
    }

    public async IAsyncEnumerable<DeploymentStreamMessage> SubscribeStreamAsync(
        string deploymentId,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var subs = _streamSubscribers.GetOrAdd(deploymentId, _ => new ConcurrentDictionary<Guid, Channel<DeploymentStreamMessage>>());
        var subId = Guid.NewGuid();
        var channel = Channel.CreateBounded<DeploymentStreamMessage>(new BoundedChannelOptions(500)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleWriter = false,
            SingleReader = true
        });

        subs[subId] = channel;

        // Mevcut durumu selamlama olarak gönder
        var current = await _deploymentRepo.GetByIdAsync(deploymentId);
        if (current != null)
        {
            var initialPayload = JsonSerializer.Serialize(new DeploymentStepChangedEventPayload(
                "step_changed",
                deploymentId,
                current.CurrentStep,
                DateTime.UtcNow.ToString("o")
            ), CorvusJsonSerializerContext.Default.DeploymentStepChangedEventPayload);

            channel.Writer.TryWrite(new DeploymentStreamMessage("step_changed", initialPayload));

            if (!string.IsNullOrEmpty(current.LogOutput))
            {
                var logPayload = JsonSerializer.Serialize(new DeploymentLogChunkEventPayload(
                    "log",
                    deploymentId,
                    current.LogOutput,
                    DateTime.UtcNow.ToString("o")
                ), CorvusJsonSerializerContext.Default.DeploymentLogChunkEventPayload);

                channel.Writer.TryWrite(new DeploymentStreamMessage("log", logPayload));
            }

            if (current.Status == "success" || current.Status == "failed" || current.Status == "rolled_back")
            {
                var compPayload = JsonSerializer.Serialize(new DeploymentCompletedEventPayload(
                    "completed",
                    deploymentId,
                    current.Status,
                    current.DurationMs,
                    current.NewDigest,
                    current.ErrorMessage,
                    DateTime.UtcNow.ToString("o")
                ), CorvusJsonSerializerContext.Default.DeploymentCompletedEventPayload);

                channel.Writer.TryWrite(new DeploymentStreamMessage("completed", compPayload));
                channel.Writer.Complete();
            }
        }

        try
        {
            while (await channel.Reader.WaitToReadAsync(cancellationToken))
            {
                while (channel.Reader.TryRead(out var msg))
                {
                    yield return msg;
                }
            }
        }
        finally
        {
            subs.TryRemove(subId, out _);
        }
    }

    private static bool IsSelfContainer(DockerContainerInspectInfo inspect, string containerId, string originalName)
    {
        string hostName = Environment.MachineName;
        if (!string.IsNullOrWhiteSpace(hostName))
        {
            if (containerId.StartsWith(hostName, StringComparison.OrdinalIgnoreCase) ||
                hostName.StartsWith(containerId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        if (inspect.Config?.Env != null)
        {
            foreach (var env in inspect.Config.Env)
            {
                if (env.StartsWith("CORVUS_PORT=", StringComparison.OrdinalIgnoreCase) ||
                    env.StartsWith("CORVUS_DATA_DIR=", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        string img = inspect.Config?.Image ?? inspect.Image ?? string.Empty;
        if (originalName.Contains("corvus", StringComparison.OrdinalIgnoreCase) ||
            img.Contains("corvus", StringComparison.OrdinalIgnoreCase) ||
            containerId.Contains("corvus", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private void DispatchStreamMessage(string deploymentId, DeploymentStreamMessage message)
    {
        if (_streamSubscribers.TryGetValue(deploymentId, out var subs))
        {
            foreach (var channel in subs.Values)
            {
                channel.Writer.TryWrite(message);
            }
        }
    }

    private void DispatchGlobalEvent(string eventType, string payloadJson)
    {
        try
        {
            _eventBroadcaster.Broadcast(eventType, payloadJson);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Global event yayını sırasında hata: {EventType}", eventType);
        }
    }
}
