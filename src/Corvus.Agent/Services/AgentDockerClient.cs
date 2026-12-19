using Corvus.Shared;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Corvus.Agent.Models;

namespace Corvus.Agent.Services;

public interface IAgentDockerClient
{
    Task<List<SystemContainerCacheEntity>?> GetContainersAsync(CancellationToken ct = default);
    Task<DockerRpcResponse> ExecuteRpcActionAsync(DockerRpcRequest request, CancellationToken ct = default);
}

public partial class AgentDockerClient : IAgentDockerClient
{
    private static readonly Regex ProjectNameRegex = new(@"\A[a-z0-9][a-z0-9_-]{0,127}\z", RegexOptions.Compiled);
    private static readonly Regex ContainerIdRegex = new(@"^[a-zA-Z0-9_.-]{1,128}$", RegexOptions.Compiled);

    private readonly string _socketPath;

    public AgentDockerClient(string socketPath = "/var/run/docker.sock")
    {
        _socketPath = socketPath;
    }

    public async Task<List<SystemContainerCacheEntity>?> GetContainersAsync(CancellationToken ct = default)
    {
        var containers = new List<SystemContainerCacheEntity>();

        if (!File.Exists(_socketPath))
        {
            return null; // No authoritative snapshot available.
        }

        try
        {
            string rawJson = await SendDockerHttpAsync("GET", "/containers/json?all=1", ct);
            using var doc = JsonDocument.Parse(rawJson);

            string nowIso = DateTime.UtcNow.ToString("o");

            foreach (var elem in doc.RootElement.EnumerateArray())
            {
                string id = elem.GetProperty("Id").GetString() ?? "";
                string shortId = id.Length > 12 ? id[..12] : id;

                string name = "";
                if (elem.TryGetProperty("Names", out var names) && names.GetArrayLength() > 0)
                {
                    name = names[0].GetString()?.TrimStart('/') ?? shortId;
                }

                string image = elem.TryGetProperty("Image", out var img) ? img.GetString() ?? "" : "";
                string state = elem.TryGetProperty("State", out var st) ? st.GetString() ?? "unknown" : "unknown";
                string status = elem.TryGetProperty("Status", out var stat) ? stat.GetString() ?? "" : "";

                containers.Add(new SystemContainerCacheEntity
                {
                    ContainerId = id,
                    ComposeProject = Label(elem, ProjectLabel),
                    Name = name,
                    Image = image,
                    State = state,
                    Status = status,
                    PortsJson = elem.TryGetProperty("Ports", out var ports) && ports.ValueKind == JsonValueKind.Array
                        ? ports.GetRawText() : "[]",
                    UpdatedAt = nowIso
                });
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return null; }

        return containers;
    }

    internal static bool RequiresDockerWrite(string action) => action is
        "start" or "stop" or "pause" or "unpause" or "restart" or "delete" or
        "managed.save" or "managed.up" or "resources.update" or "assets.change";

    public async Task<DockerRpcResponse> ExecuteRpcActionAsync(DockerRpcRequest request, CancellationToken ct = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (request.ExpiresAtUnixMs is long expires)
        {
            var remaining = expires - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (remaining <= 0) return new(false, "Command expired before execution.");
            deadline.CancelAfter(TimeSpan.FromMilliseconds(Math.Min(remaining, 600000)));
            ct = deadline.Token;
        }
        ct.ThrowIfCancellationRequested();
        string action = request.Action.ToLowerInvariant();
        if (action.StartsWith("host.", StringComparison.Ordinal))
            return await LinuxTools.ExecuteAsync(request, ct);
        if (DockerReadOnly && RequiresDockerWrite(action)) return new(false, "403");
        if (action == "assets.change") return await ChangeAssetAsync(request, ct);
        if (action.StartsWith("inventory.", StringComparison.Ordinal))
        {
            string kind = action["inventory.".Length..];
            if (DockerAssets.PathFor(kind) is not { } path) return new(false, "unsupported");
            try
            {
                var data = await SendDockerHttpRawAsync("GET", path, ct);
                return new(true, Assets: DockerAssets.Read(kind, data));
            }
            catch (Exception) when (!ct.IsCancellationRequested) { return new(false, "unavailable"); }
        }
        if (action == "files.manage") return ManagedFiles.Rpc(request, ct);
        if (action is "resources.read" or "resources.update")
            return await HandleResourcesAsync(request, ct);
        if (action.StartsWith("managed.", StringComparison.Ordinal))
        {
            return await HandleComposeRpcActionAsync(action, request, ct);
        }

        if (action.StartsWith("systemd."))
        {
            return await HandleSystemdRpcActionAsync(action, request, ct);
        }

        if (!File.Exists(_socketPath))
        {
            return new DockerRpcResponse(Success: false, Message: "Docker socket not found on agent host.");
        }

        if (string.IsNullOrWhiteSpace(request.ContainerId))
        {
            return new DockerRpcResponse(Success: false, Message: "ContainerId is required.");
        }

        string cid = request.ContainerId.Trim();
        if (!ContainerIdRegex.IsMatch(cid))
        {
            return new DockerRpcResponse(Success: false, Message: "Invalid ContainerId format.");
        }

        string escapedCid = Uri.EscapeDataString(cid);

        try
        {
            switch (action)
            {
                case "start":
                    await SendDockerHttpAsync("POST", $"/containers/{escapedCid}/start", ct);
                    return new DockerRpcResponse(Success: true, Message: $"Container {cid} started.");

                case "stop":
                    await SendDockerHttpAsync("POST", $"/containers/{escapedCid}/stop", ct);
                    return new DockerRpcResponse(Success: true, Message: $"Container {cid} stopped.");

                case "pause":
                case "unpause":
                    await SendDockerHttpAsync("POST", $"/containers/{escapedCid}/{action}", ct);
                    return new(true, $"Container {cid}: {action}.");
                case "restart":
                    await SendDockerHttpAsync("POST", $"/containers/{escapedCid}/restart", ct);
                    return new DockerRpcResponse(Success: true, Message: $"Container {cid} restarted.");

                case "delete":
                    await SendDockerHttpAsync("DELETE", $"/containers/{escapedCid}?force=true&v=false", ct);
                    return new DockerRpcResponse(Success: true, Message: $"Container {cid} deleted.");

                case "stats":
                    byte[] stats = await SendDockerHttpRawAsync("GET", $"/containers/{escapedCid}/stats?stream=false", ct);
                    return new DockerRpcResponse(true, Stats: ParseStats(cid, stats));
                case "logs":
                    int tail = Math.Clamp(request.TailLines ?? 100, 1, 1000);
                    byte[] logBytes = await SendDockerHttpRawAsync("GET", $"/containers/{escapedCid}/logs?stdout=1&stderr=1&tail={tail}", ct);
                    var lines = DemuxDockerStream(logBytes);
                    return new DockerRpcResponse(Success: true, Logs: lines);

                default:
                    return new DockerRpcResponse(Success: false, Message: $"Unknown action: {request.Action}");
            }
        }
        catch (Exception ex)
        {
            return new DockerRpcResponse(Success: false, Message: $"Docker operation failed: {ex.Message}");
        }
    }

    public static ContainerStatsDto ParseStats(string id, ReadOnlyMemory<byte> json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var cpu = root.GetProperty("cpu_stats");
        var prev = root.GetProperty("precpu_stats");
        static long Usage(JsonElement e) => e.GetProperty("cpu_usage").GetProperty("total_usage").GetInt64();
        long delta = Usage(cpu) - Usage(prev);
        long total = cpu.GetProperty("system_cpu_usage").GetInt64() - prev.GetProperty("system_cpu_usage").GetInt64();
        if (total <= 0 || delta < 0) throw new InvalidDataException("No valid CPU interval.");
        int cores = cpu.TryGetProperty("online_cpus", out var count) ? count.GetInt32() : 1;
        var mem = root.GetProperty("memory_stats");
        long usage = mem.GetProperty("usage").GetInt64(), limit = mem.GetProperty("limit").GetInt64();
        long rx = 0, tx = 0;
        if (root.TryGetProperty("networks", out var networks) && networks.ValueKind == JsonValueKind.Object)
            foreach (var entry in networks.EnumerateObject())
            {
                rx += entry.Value.GetProperty("rx_bytes").GetInt64();
                tx += entry.Value.GetProperty("tx_bytes").GetInt64();
            }
        return new(id, delta * 100d / total * Math.Max(1, cores), usage, limit,
            limit > 0 ? usage * 100d / limit : 0, rx, tx);
    }

    private static readonly System.Text.RegularExpressions.Regex AgentUnitRegex = new(@"^[a-zA-Z0-9@_.-]+\.service$", System.Text.RegularExpressions.RegexOptions.Compiled);
}
