using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Corvus.Api.Models;

namespace Corvus.Api.Services.Deployments;

// The name changes owners during the swap. All mutations use immutable Docker IDs.
internal sealed class ContainerReplacement(IDockerHttpClient docker, DockerContainerInspectInfo old)
{
    internal const string OperationLabel = "io.corvus.deployment";
    private readonly string _name = old.Name!.TrimStart('/');
    private readonly bool _running = old.State?.Running == true;
    private readonly bool _hadHealth = old.State?.Health != null;
    private (string? StartedAt, bool HadHealth) _verified;
    private bool _stopAttempted, _renameAttempted;
    private string? _backupName;
    public string? NewId { get; private set; }
    public bool Ready { get; private set; }

    internal static void Require(DockerActionResult result)
    {
        if (!result.Success) throw new InvalidOperationException(result.Message ?? "Docker işlemi başarısız.");
    }

    private DockerContainerCreateRequest BuildRequest(string image)
    {
        var host = old.HostConfig ?? new DockerHostConfig();
        if (host.AutoRemove || old.State is null or { Paused: true } or { Restarting: true } or { Dead: true })
            throw new InvalidOperationException("Bu durumdaki konteyner güvenle yeniden oluşturulamıyor.");
        if (host.VolumesFrom is { Count: > 0 } || host.Tmpfs is { Count: > 0 })
            throw new InvalidOperationException("VolumesFrom veya tmpfs içeren hedefi Compose üzerinden güncelleyin.");

        // Preserve the original options for explicit --mount entries and -v bindings.
        // Anonymous volumes must be rebound to the resolved volume name, never recreated.
        var byTarget = (old.Mounts ?? []).ToDictionary(m => m.Destination ?? "");
        var covered = new HashSet<string>(StringComparer.Ordinal);
        var binds = new List<string>();
        foreach (var bind in host.Binds ?? [])
        {
            var parts = bind.Split(':');
            if (parts.Length == 1 && byTarget.TryGetValue(bind, out var anon) && anon.Type == "volume") continue;
            if (parts.Length is < 2 or > 3 || !byTarget.TryGetValue(parts[1], out var mount)
                || !covered.Add(parts[1]) || Source(mount) != parts[0])
                throw new InvalidOperationException("Bind kaynağı doğrulanamadı.");
            binds.Add(bind);
        }
        for (int i = 0; i < (host.Mounts?.Count ?? 0); i++)
        {
            var spec = host.Mounts![i];
            string? target = spec.GetProperty("Target").GetString();
            if (target == null || !byTarget.TryGetValue(target, out var mount)
                || spec.GetProperty("Type").GetString() != mount.Type
                || !covered.Add(target))
                throw new InvalidOperationException("Mount kaynağı doğrulanamadı.");

            var resolved = Source(mount);
            var declared = spec.TryGetProperty("Source", out var source) ? source.GetString() : null;
            if (mount.Type == "volume" && string.IsNullOrEmpty(declared))
            {
                // --mount without src allocates a new volume on every create.
                // Pin the resolved name and retain ReadOnly and VolumeOptions.
                var pinned = JsonNode.Parse(spec.GetRawText())!.AsObject();
                pinned["Source"] = resolved;
                host.Mounts[i] = JsonElement.Parse(pinned.ToJsonString());
            }
            else if (declared != resolved)
                throw new InvalidOperationException("Mount kaynağı doğrulanamadı.");
        }
        foreach (var (target, mount) in byTarget)
        {
            if (covered.Contains(target)) continue;
            if (mount.Type != "volume" || string.IsNullOrWhiteSpace(mount.Name) || !target.StartsWith('/')
                || target.Contains(':') || mount.Name.Contains(':') || mount.Mode is not (null or "" or "rw" or "ro"))
                throw new InvalidOperationException("Bağlama seçenekleri güvenle taşınamıyor.");
            binds.Add($"{mount.Name}:{target}:{(mount.RW ? "rw" : "ro")}");
        }
        host.Binds = binds;
        return new DockerContainerCreateRequest
        {
            Healthcheck = old.Config?.Healthcheck,
            ExposedPorts = old.Config?.ExposedPorts,
            StopSignal = old.Config?.StopSignal,
            StopTimeout = old.Config?.StopTimeout,
            Tty = old.Config?.Tty,
            OpenStdin = old.Config?.OpenStdin,
            StdinOnce = old.Config?.StdinOnce,
            AttachStdin = old.Config?.AttachStdin,
            AttachStdout = old.Config?.AttachStdout,
            AttachStderr = old.Config?.AttachStderr,
            Image = image, Cmd = old.Config?.Cmd, Entrypoint = old.Config?.Entrypoint,
            WorkingDir = old.Config?.WorkingDir, User = old.Config?.User,
            Env = old.Config?.Env, Labels = old.Config?.Labels, HostConfig = host,
            NetworkingConfig = old.NetworkSettings?.Networks is { } networks
                ? new DockerNetworkingConfigRequest { EndpointsConfig = networks } : null
        };
    }

    private static string Source(DockerMountInfo mount) => mount switch
    {
        { Type: "bind", Source: { Length: > 0 } source } => source,
        { Type: "volume", Name: { Length: > 0 } name } => name,
        _ => throw new InvalidOperationException("Desteklenmeyen bağlantı türü.")
    };

    public async Task ReplaceAsync(string image, string digest, Func<Task> beforeStart, string operationId)
    {
        var request = BuildRequest(image);
        // Bridge the gap between Docker create and persisting the replacement ID.
        // Copy the labels so the original retains its own provenance on rollback.
        request.Labels = new Dictionary<string, string>(request.Labels ?? [])
        {
            [OperationLabel] = $"{operationId}:{old.Id}"
        };
        var current = await docker.InspectContainerAsync(old.Id);
        if (current?.Id != old.Id || current.Name != old.Name || current.State?.Running != _running)
            throw new InvalidOperationException("Dağıtım sırasında hedef değişti.");
        if (_running)
        {
            _stopAttempted = true;
            Require(await docker.StopContainerAsync(old.Id));
        }
        _backupName = $"{_name}_corvus_backup_{operationId}";
        _renameAttempted = true;
        Require(await docker.RenameContainerAsync(old.Id, _backupName));
        var created = await docker.CreateContainerAsync(_name, request);
        if (string.IsNullOrWhiteSpace(created?.Id) || created.Id == old.Id)
            throw new InvalidOperationException("Yeni konteyner oluşturulamadı.");
        NewId = created.Id;
        var check = await docker.InspectContainerAsync(NewId);
        if (check?.Id != NewId || check.Name?.TrimStart('/') != _name)
            throw new InvalidOperationException("Yeni konteyner kimliği doğrulanamadı.");
        // Keep the tag for future update checks. Docker resolves it on create.
        // Verify the actual content ID before starting the replacement.
        if (!string.Equals(check.Image, digest, StringComparison.Ordinal))
            throw new InvalidOperationException("Oluşturulan örneğin imaj kimliği değişti.");
        VerifyMounts(old, check);
        await beforeStart();
        if (_running)
        {
            Require(await docker.StartContainerAsync(NewId));
            _verified = await WaitHealthyAsync(docker, NewId, _hadHealth);
        }
        Ready = true;
    }

    internal static void VerifyMounts(DockerContainerInspectInfo old, DockerContainerInspectInfo check)
    {
        foreach (var mount in old.Mounts ?? [])
        {
            if (check.Mounts?.Any(m => m.Type == mount.Type && m.Destination == mount.Destination
                && m.RW == mount.RW && Source(m) == Source(mount)) != true)
                throw new InvalidOperationException("Yeni konteynerin veri bağlantısı farklı.");
        }
        // Image VOLUME declarations can hide a subtree even when every original
        // mount above still matches. Existing nested mounts have already been verified.
        var targets = (old.Mounts ?? []).Select(m => m.Destination!.TrimEnd('/')).ToHashSet(StringComparer.Ordinal);
        foreach (var added in check.Mounts ?? [])
        {
            var path = added.Destination?.TrimEnd('/');
            if (path == null || (!targets.Contains(path) &&
                targets.Any(parent => path.StartsWith(parent + "/", StringComparison.Ordinal))))
                throw new InvalidOperationException("Yeni bir bağlantı mevcut veri yolunu örtüyor.");
        }
    }

    internal static async Task<(string? StartedAt, bool HadHealth)> WaitHealthyAsync(IDockerHttpClient client, string id,
        bool requireHealth = false, CancellationToken cancellationToken = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));
        var elapsed = Stopwatch.StartNew();
        string? started = null;
        while (true)
        {
            await Task.Delay(500, deadline.Token);
            var info = await client.InspectForRecoveryAsync(id, deadline.Token);
            if (info?.State is not { Running: true, Restarting: false, OOMKilled: false, Paused: false, Dead: false } state
                || state.Health?.Status == "unhealthy" || info.RestartCount > 0
                || (started != null && started != state.StartedAt))
                throw new InvalidOperationException($"Konteyner çalışmıyor veya sağlıksız ({info?.State?.Health?.Status}).");
            started = state.StartedAt;
            if (state.Health?.Status == "healthy" || (!requireHealth && state.Health == null && elapsed.Elapsed >= TimeSpan.FromSeconds(3.5)))
                return (started, state.Health != null);
        }
    }

    public async Task<bool> RestoreAsync()
    {
        if (Ready || (!_renameAttempted && !_stopAttempted)) return false;
        var backup = await docker.InspectContainerAsync(old.Id);
        if (backup?.Id != old.Id) throw new InvalidOperationException("Yedek bulunamadı, yeni örnek korundu.");
        var backupName = backup.Name?.TrimStart('/');
        if (backupName != _name && backupName != _backupName)
            throw new InvalidOperationException("Yedek adı değişti, otomatik geri alma iptal edildi.");
        if (NewId != null)
        {
            var candidate = await docker.InspectContainerAsync(NewId);
            if (candidate?.Id != NewId || candidate.Name?.TrimStart('/') != _name)
                throw new InvalidOperationException("Yeni örnek doğrulanamadı.");
            Require(await docker.DeleteContainerAsync(NewId, force: true, removeVolumes: false));
        }
        if (_renameAttempted)
        {
            var rename = await docker.RenameContainerAsync(old.Id, _name);
            if (!rename.Success && backupName != _name) Require(rename);
        }
        if (_running && backup.State?.Running != true) Require(await docker.StartContainerAsync(old.Id));
        if (_running) await WaitHealthyAsync(docker, old.Id, _hadHealth);
        var restored = await docker.InspectContainerAsync(old.Id);
        if (restored?.Id != old.Id || restored.Name?.TrimStart('/') != _name || restored.State?.Running != _running)
            return false;
        return !_running || (restored.State is { Restarting: false, OOMKilled: false, Paused: false, Dead: false }
            && (restored.State.Health?.Status == "healthy" || (!_hadHealth && restored.State.Health == null)));
    }

    public async Task VerifyHandoffAsync()
    {
        if (!Ready || NewId == null) throw new InvalidOperationException("Devir doğrulanmadı.");
        var backup = await docker.InspectContainerAsync(old.Id);
        var active = await docker.InspectContainerAsync(NewId);
        if (backup?.Id != old.Id || backup.Name?.TrimStart('/') != _backupName || backup.State?.Running != false
            || active?.Id != NewId || active.Name?.TrimStart('/') != _name || active.State?.Running != _running
            || active.State is { Restarting: true } or { Paused: true } or { Dead: true }
            || active.State is { OOMKilled: true } || active.RestartCount > 0
            || (_running && (active.State.StartedAt != _verified.StartedAt
                || active.State.Health?.Status != (_verified.HadHealth ? "healthy" : null))))
            throw new InvalidOperationException("Devir sonrası durum değişti, yedek korunuyor.");
    }

    public async Task RetireBackupAsync()
    {
        await VerifyHandoffAsync();
        Require(await docker.DeleteContainerAsync(old.Id, force: false, removeVolumes: false));
    }
}
