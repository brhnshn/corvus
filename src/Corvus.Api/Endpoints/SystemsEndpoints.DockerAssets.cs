using Corvus.Api.Data;
using Corvus.Api.Models;
using Corvus.Api.Models.Systems;
using Corvus.Api.Services;
using Corvus.Api.Services.Docker;
using Corvus.Api.Services.Systems;
using Corvus.Shared;

namespace Corvus.Api.Endpoints;

public static partial class SystemsEndpoints
{
    internal static async Task<IResult> ChangeDockerAssetAsync(string id, string kind, DockerAssetCommand command,
        HttpContext context, IDockerHttpClient docker, ISystemTunnelManager tunnels, IAuthService auth,
        IConfiguration configuration, IActivityLogRepository audit, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!auth.IsAuthEnabled || !string.Equals(context.Items["Corvus_Role"] as string, "admin", StringComparison.OrdinalIgnoreCase)
            || IsReadOnlyDocker(configuration["CORVUS_DOCKER_READ_ONLY"], id == "local-host" ? DockerEndpoint.ConfiguredValue(configuration) : null))
            return Results.StatusCode(403);
        if (id is "local" || string.IsNullOrWhiteSpace(id) || id.Length > 128 ||
            id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')) ||
            context.Request.Headers["X-System-Id"] is not { Count: 1 } header || header[0] != id ||
            context.Request.Query["systemId"].Any(v => v != id) || kind != command.Kind || !command.Valid())
            return Results.StatusCode(400);

        string operation = Guid.NewGuid().ToString("N");
        Task Log(string stage) => audit.InsertAsync(new ActivityLogEntry
        {
            Id = $"{operation}:{stage}", ActorUsername = context.Items["Corvus_User"] as string ?? context.User.Identity?.Name ?? "admin",
            ActionType = $"docker_{kind}_{command.Operation}_{stage}", Category = "docker", SystemId = id,
            TargetResource = command.Container == null ? command.Target : $"{command.Target}/{command.Container}"
        });
        await Log("started");
        int status;
        try
        {
            ct.ThrowIfCancellationRequested();
            status = id == "local-host" ? await docker.ChangeAssetAsync(command, ct)
                : await ChangeRemoteAssetAsync(id, command, tunnels, ct);
        }
        catch (OperationCanceledException) { status = 504; }
        catch (Exception) { status = 502; }
        await Log(status == 204 ? "success" : status is 502 or 504 ? "unconfirmed" : $"failed_{status}");
        return Results.StatusCode(status);
    }

    internal static async Task<int> ChangeRemoteAssetAsync(string id, DockerAssetCommand command,
        ISystemTunnelManager tunnels, CancellationToken ct)
    {
        if (!tunnels.IsConnected(id)) return 503;
        var capabilities = await tunnels.SendDockerRequestAsync(id, new("systemd.capabilities"), TimeSpan.FromSeconds(6)).WaitAsync(ct);
        if (!tunnels.IsConnected(id)) return 503;
        if (!capabilities.Success) return capabilities.Message?.StartsWith("Unknown systemd action:", StringComparison.Ordinal) == true ? 501 : 502;
        if (capabilities.Capabilities is not { Docker: true, AssetManagement: true }) return 501;
        ct.ThrowIfCancellationRequested();
        var reply = await tunnels.SendDockerRequestAsync(id, new("assets.change", HasAdminSession: true, AssetCommand: command),
            TimeSpan.FromSeconds(command.Operation == "pull" ? 185 : 25)).WaitAsync(ct);
        if (reply.Success) return reply.Message == "204" ? 204 : 502;
        return reply.Message switch
        {
            "400" => 400, "403" => 403, "404" => 404, "409" => 409, "429" => 429, "504" => 504,
            "ContainerId is required." or "Unknown action: assets.change" => 501,
            "Agent command queue is full." => 429,
            "System is offline or tunnel is closed." or "Agent connection changed." => 503,
            "Agent response timed out. Operation outcome unknown." => 504,
            _ => 502
        };
    }
}
