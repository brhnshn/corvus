using Corvus.Api.Data;
using Corvus.Api.Models;
using Corvus.Api.Models.Systems;
using Corvus.Api.Services;
using Corvus.Api.Services.Docker;
using Corvus.Api.Services.Systems;

namespace Corvus.Api.Endpoints;

// Actions describe Corvus permissions and available tools. The daemon, stack ownership
// checks and per-unit policy still decide whether a particular operation may proceed.
public sealed record TargetCapabilities(string SystemId, string Status, bool Docker, bool Compose,
    bool Systemd, bool Journal, string[] Actions)
{
    internal static TargetCapabilities Missing(string id, string status) =>
        new(id, status, false, false, false, false, []);

    internal static TargetCapabilities Online(string id, AgentCapabilities tools, bool admin, bool readOnly = false)
    {
        bool manageDocker = admin && tools.Docker && !readOnly && !tools.DockerReadOnly;
        bool files = manageDocker && tools.ComposeFiles;
        bool compose = files && tools.Compose;
        bool journal = admin && tools.Journal;
        List<string> actions = [];
        if (tools.Docker) actions.Add("docker.read");
        if (manageDocker) actions.Add("docker.manage");
        if (manageDocker && tools.Terminal) actions.Add("docker.terminal");
        if (manageDocker && tools.AssetManagement) actions.Add("docker.assets");
        if (manageDocker && tools.Resources) actions.Add("docker.resources");
        if (files) actions.Add("compose.files");
        if (compose) actions.Add("compose.manage");
        if (tools.Systemd) actions.Add("systemd.read");
        if (admin && tools.Systemd) actions.Add("systemd.manage");
        if (journal) actions.Add("journal.read");
        return new(id, "online", tools.Docker, compose, tools.Systemd, journal, actions.ToArray());
    }
}

public static partial class SystemsEndpoints
{
    private static async Task<IResult> ReadCapabilitiesAsync(string id, ISystemRepository repo,
        IDockerHttpClient docker, ISystemTunnelManager tunnels, IAuthService auth,
        IConfiguration configuration, HttpContext context, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        bool admin = !auth.IsAuthEnabled ||
            string.Equals(context.Items["Corvus_Role"] as string, "admin", StringComparison.OrdinalIgnoreCase);
        TargetCapabilities? result = id is "local-host" or "local"
            ? await LocalCapabilitiesAsync(id, admin, docker.CanListContainersAsync, HostTools.Current,
                IsReadOnlyDocker(configuration["CORVUS_DOCKER_READ_ONLY"], DockerEndpoint.ConfiguredValue(configuration)), ct, auth.IsAuthEnabled)
            : await RemoteCapabilitiesAsync(id, admin, repo, tunnels, ct, auth.IsAuthEnabled,
                IsReadOnlyDocker(configuration["CORVUS_DOCKER_READ_ONLY"], null));
        if (id is "local-host" or "local" && result != null &&
            context.RequestServices.GetService<SetupAccess>()?.Status.Policy is { } policy)
        {
            result = result with {
                Systemd = result.Systemd && policy.Systemd, Journal = result.Journal && policy.Systemd,
                Compose = result.Compose && policy.Docker,
                Actions = result.Actions.Where(a => a switch {
                    "systemd.read" or "systemd.manage" or "journal.read" => policy.Systemd,
                    "docker.read" => true, _ => policy.Docker
                }).ToArray()
            };
        }
        return result is null ? Results.NotFound()
            : Results.Json(result, CorvusJsonSerializerContext.Default.TargetCapabilities);
    }

    internal static bool IsReadOnlyDocker(string? flag, string? endpoint)
    {
        if (flag == "1" || string.Equals(flag, "true", StringComparison.OrdinalIgnoreCase)) return true;
        // Older monitoring deployments predate the explicit read-only flag.
        try { return DockerEndpoint.Parse(endpoint) is { TcpHost: "docker-read", TcpPort: 2375 }; }
        catch (NotSupportedException) { return true; }
    }

    internal static async Task<TargetCapabilities> LocalCapabilitiesAsync(string id, bool admin,
        Func<CancellationToken, Task<bool>> canList, HostTools tools, bool readOnly, CancellationToken ct, bool authenticated = true)
    {
        var probes = Task.WhenAll(tools.Systemd, tools.Journal, tools.Compose);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(2));
        bool available = false;
        try { available = await canList(limit.Token); }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is IOException or HttpRequestException
            or OperationCanceledException or UnauthorizedAccessException or NotSupportedException or System.Text.Json.JsonException) { }
        await probes.WaitAsync(ct);
        var snapshot = new AgentCapabilities(available, await tools.Compose != ComposeCommand.None,
            await tools.Systemd, await tools.Journal, ComposeFiles: available, Terminal: available, Resources: available,
            AssetManagement: available && authenticated);
        return TargetCapabilities.Online(id, snapshot, admin, readOnly);
    }

    internal static async Task<TargetCapabilities?> RemoteCapabilitiesAsync(string id, bool admin,
        ISystemRepository repo, ISystemTunnelManager tunnels, CancellationToken ct, bool authenticated = true, bool assetsReadOnly = false)
    {
        if (await repo.GetByIdAsync(id) is null) return null;
        if (!tunnels.IsConnected(id)) return TargetCapabilities.Missing(id, "offline");
        ct.ThrowIfCancellationRequested();
        var reply = await tunnels.SendDockerRequestAsync(id, new DockerRpcRequest("systemd.capabilities"),
            TimeSpan.FromSeconds(6)).WaitAsync(ct);
        if (!tunnels.IsConnected(id)) return TargetCapabilities.Missing(id, "offline");
        if (reply is { Success: true, Capabilities: { } tools })
            return TargetCapabilities.Online(id, authenticated ? tools with { AssetManagement = tools.AssetManagement && !assetsReadOnly }
                : tools with { Terminal = false, Resources = false, AssetManagement = false }, admin, assetsReadOnly);

        // Never forward agent error text, paths, logs or unrelated RPC fields.
        bool old = !reply.Success && reply.Message is "Unknown systemd action: systemd.capabilities"
            or "Systemd is only supported on Linux hosts.";
        return TargetCapabilities.Missing(id, old ? "upgrade_required" : "unavailable");
    }
}
