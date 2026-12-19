using Corvus.Api.Data;
using Corvus.Api.Models;

namespace Corvus.Api.Services.Deployments;

public partial class DeploymentEngine : IHostedService
{
    private readonly SemaphoreSlim _admission = new(1, 1);
    private bool _closing;

    private readonly CancellationTokenSource _recoveryStop = new();
    private readonly List<Task> _retries = [];

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_deploymentRepo is IDeploymentJournal journal)
        {
            foreach (var entry in await journal.InterruptedAsync())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!await TryRecoverAsync(entry, cancellationToken))
                {
                    var leases = new List<IDisposable>();
                    foreach (var key in new[] { entry.TargetId, $"name:{entry.TargetName}", entry.ReplacementId })
                        if (key != null && _lockManager.TryAcquireLock(key, out var lease)) leases.Add(lease);
                    _retries.Add(RetryRecoveryAsync(entry, leases, _recoveryStop.Token));
                }
            }
        }
        await _deploymentRepo.CleanupStaleDeploymentsAsync();
    }

    private async Task RetryRecoveryAsync(DeploymentCheckpoint entry, List<IDisposable> leases, CancellationToken ct)
    {
        try
        {
            for (var seconds = 2; ; seconds = Math.Min(60, seconds * 2))
            {
                await Task.Delay(TimeSpan.FromSeconds(seconds), ct);
                try
                {
                    if (await TryRecoverAsync(entry, ct)) return;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    _logger.LogError(ex, "Kurtarma sonucu kaydedilemedi, yeniden denenecek: {Id}", entry.Id);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            foreach (var lease in leases) lease.Dispose();
        }
    }

    private async Task<bool> TryRecoverAsync(DeploymentCheckpoint entry, CancellationToken ct)
    {
        string outcome, message;
        try
        {
            (outcome, message) = await RecoverAsync(entry, ct);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is { } status && !RetryableStatus((int)status))
        {
            outcome = "failed";
            message = $"Elle doğrulama gerekli. Docker HTTP {(int)status}. Yetkiyi ve hedef kimliğini kontrol edin. Eski ID {entry.TargetId}, yeni ID {entry.ReplacementId ?? "bilinmiyor"}.";
            _logger.LogError(ex, "Docker kurtarma isteğini reddetti: {Id}", entry.Id);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TimeoutException)
        {
            ct.ThrowIfCancellationRequested();
            _logger.LogWarning(ex, "Docker yanıtı alınamadı, kurtarma yeniden denenecek: {Id}", entry.Id);
            return false;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            outcome = "failed";
            message = $"Elle doğrulama gerekli. Eski ID {entry.TargetId}, yeni ID {entry.ReplacementId ?? "bilinmiyor"}. {ex.Message}";
            _logger.LogError(ex, "Yarım kalan dağıtım doğrulanamadı: {Id}", entry.Id);
        }
        ct.ThrowIfCancellationRequested();
        await _deploymentRepo.CompleteAsync(entry.Id, outcome, entry.NewDigest, 0,
            outcome == "success" ? null : message, message);
        return true;
    }

    private static bool RetryableStatus(int status) => status is 408 or 425 or 429 or >= 500;

    private static void RequireRecoveryAction(DockerActionResult result)
    {
        if (!result.Success && result.StatusCode >= 400)
            throw new HttpRequestException(result.Message, null, (System.Net.HttpStatusCode)result.StatusCode);
        ContainerReplacement.Require(result);
    }

    // Restart recovery never deletes or stops containers, including failed candidates.
    private async Task<(string Outcome, string Message)> RecoverAsync(DeploymentCheckpoint entry, CancellationToken ct)
    {
        var original = entry.TargetName;
        var backup = $"{original}_corvus_backup_{entry.Id}";
        var interrupted = $"{original}_interrupted_{entry.Id}";
        var old = await _dockerClient.InspectForRecoveryAsync(entry.TargetId, ct);
        if (old?.Id != entry.TargetId || old.State is not { Paused: false, Dead: false, Restarting: false }
            || IsSelfContainer(old, old.Id, original) || entry.ReplacementId == old.Id
            || (entry.OldDigest != null && old.Image != entry.OldDigest))
            throw new InvalidOperationException("Önceki hedef doğrulanamadı.");

        var name = old.Name?.TrimStart('/');
        if (name != original && name != backup)
            throw new InvalidOperationException("Önceki örnek dışarıdan yeniden adlandırılmış.");
        if (old.State.Running && (name == backup || !entry.WasRunning))
            throw new InvalidOperationException("Önceki örnek beklenmedik biçimde çalışıyor.");

        var owner = await _dockerClient.InspectForRecoveryAsync(original, ct);
        if (name == original && owner?.Id != old.Id)
            throw new InvalidOperationException("Özgün ad önceki kimlikle eşleşmiyor.");
        if (entry.ReplacementId != null && owner?.Id != entry.ReplacementId)
        {
            // A second interruption may happen after parking the candidate.
            var parked = await _dockerClient.InspectForRecoveryAsync(entry.ReplacementId, ct);
            // The normal rollback may already have removed the candidate. Only
            // the strict inspect's 404 and a free or original-owned name allow this.
            if (parked == null ? owner != null && owner.Id != old.Id :
                parked.Id != entry.ReplacementId || parked.Name?.TrimStart('/') != interrupted
                || parked.State is not { Status: "created", Running: false })
                throw new InvalidOperationException("Kayıtlı yeni örneğin durumu belirsiz.");
        }

        if (name == backup && owner != null)
        {
            if (string.IsNullOrWhiteSpace(owner.Id) || owner.Id == old.Id || owner.Name?.TrimStart('/') != original
                || owner.State is not { Paused: false, Dead: false, Restarting: false }
                || IsSelfContainer(owner, owner.Id, original)
                || (entry.NewDigest != null && owner.Image != entry.NewDigest))
                throw new InvalidOperationException("Hedef adı veya imajı doğrulanamadı.");

            if (entry.ReplacementId == null)
            {
                if (entry.CurrentStep != "recreating" || string.IsNullOrWhiteSpace(entry.NewDigest)
                    || owner.Config?.Labels?.GetValueOrDefault(ContainerReplacement.OperationLabel) != $"{entry.Id}:{old.Id}"
                    || owner.State is not { Status: "created", Running: false })
                    throw new InvalidOperationException("Kayıtsız örneğin bu devre ait olduğu doğrulanamadı.");
            }
            else if (entry.ReplacementId != owner.Id)
                throw new InvalidOperationException("Hedef adı başka bir örnekte.");

            if (owner.State.Running)
            {
                if (!entry.WasRunning || entry.CurrentStep is not ("healthcheck" or "live")
                    || string.IsNullOrWhiteSpace(entry.NewDigest))
                    throw new InvalidOperationException("Çalışan örneğin devir kaydı eksik.");
                ContainerReplacement.VerifyMounts(old, owner);
                await ConfirmRunningAsync(owner.Id, original, HasProbe(old) || HasProbe(owner), ct);
                var preserved = await _dockerClient.InspectForRecoveryAsync(old.Id, ct);
                if (preserved?.Id != old.Id || preserved.Name?.TrimStart('/') != backup || preserved.State?.Running != false)
                    throw new InvalidOperationException("Yedek devir sırasında değişti.");
                return ("success", $"Yeni örnek {owner.Id} yeniden doğrulandı. Yedek {old.Id} korundu.");
            }

            if (owner.State.Status != "created")
                throw new InvalidOperationException("Yeni örnek daha önce çalışmış olabilir.");
            RequireRecoveryAction(await _dockerClient.RenameContainerAsync(owner.Id, interrupted, ct));
        }

        if (name == backup)
            RequireRecoveryAction(await _dockerClient.RenameContainerAsync(old.Id, original, ct));
        var restored = await _dockerClient.InspectForRecoveryAsync(old.Id, ct);
        if (restored?.Id != old.Id || restored.Name?.TrimStart('/') != original || restored.State == null
            || (!entry.WasRunning && restored.State.Running))
            throw new InvalidOperationException("Özgün durum doğrulanamadı.");
        if (entry.WasRunning)
        {
            if (!restored.State.Running)
                RequireRecoveryAction(await _dockerClient.StartContainerAsync(old.Id, ct));
            await ConfirmRunningAsync(old.Id, original, HasProbe(old), ct);
        }
        return ("rolled_back", "Kesintiye uğrayan dağıtımın özgün örneği geri yüklendi.");
    }

    private static bool HasProbe(DockerContainerInspectInfo container) =>
        container.State?.Health != null || (container.Config?.Healthcheck is { } probe
            && probe.TryGetProperty("Test", out var test) && test.GetArrayLength() > 0 && test[0].GetString() != "NONE");

    private async Task ConfirmRunningAsync(string id, string name, bool requireHealth, CancellationToken ct)
    {
        var verified = await ContainerReplacement.WaitHealthyAsync(_dockerClient, id, requireHealth, ct);
        var current = await _dockerClient.InspectForRecoveryAsync(id, ct);
        if (current?.Id != id || current.Name?.TrimStart('/') != name || current.RestartCount > 0
            || current.State is not { Running: true, Restarting: false, OOMKilled: false, Paused: false, Dead: false }
            || current.State.StartedAt != verified.StartedAt
            || current.State.Health?.Status != (verified.HadHealth ? "healthy" : null))
            throw new InvalidOperationException("Örnek sağlık kontrolünden sonra değişti.");
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        Task[] active;
        await _admission.WaitAsync(cancellationToken);
        try
        {
            _closing = true;
            active = _completionSources.Values.Select(x => (Task)x.Task).ToArray();
        }
        finally { _admission.Release(); }
        _recoveryStop.Cancel();
        await Task.WhenAll(active.Concat(_retries)).WaitAsync(cancellationToken);
    }
}
