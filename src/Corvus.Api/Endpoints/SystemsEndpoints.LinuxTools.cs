using Corvus.Api.Data;
using Corvus.Api.Models;
using Corvus.Api.Models.Systems;
using Corvus.Api.Services;
using Corvus.Api.Services.Systems;

namespace Corvus.Api.Endpoints;

public static partial class SystemsEndpoints
{
    private static void MapLinuxTools(RouteGroupBuilder group)
    {
        group.MapGet("/{id}/tools/{kind}", ReadLinuxTools).RequireAdmin();
        group.MapPost("/{id}/tools/control", ControlLinuxTools).RequireAdmin();
    }

    internal static bool MatchesLinuxTarget(string id, HttpContext ctx) =>
        id is { Length: > 0 and <= 128 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') &&
        ctx.Request.Headers["X-System-Id"].Concat(ctx.Request.Query["systemId"]).All(x => x == id);

    private static async Task<DockerRpcResponse> HostRpc(string id, DockerRpcRequest req, ISystemTunnelManager tunnel, CancellationToken ct)
    {
        if (id is "local-host" or "local") return await LinuxTools.ExecuteAsync(req, ct);
        if (!tunnel.IsConnected(id)) return new(false);
        try { return await tunnel.SendDockerRequestAsync(id, req, TimeSpan.FromSeconds(8)).WaitAsync(ct); }
        catch (Exception) when (!ct.IsCancellationRequested) { return new(false); }
    }

    internal static async Task<IResult> ReadLinuxTools(string id, string kind, HttpContext context,
        ISystemTunnelManager tunnel, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!MatchesLinuxTarget(id, context) || kind is not ("processes" or "storage" or "jobs"))
            return Results.BadRequest();
        if (!context.User.IsInRole("admin")) return Results.StatusCode(403);
        if (kind == "jobs" && !SetupGate.Remote(id) && context.RequestServices?.GetService<SetupAccess>()?.Status.Policy is { Systemd:false })
            return Results.StatusCode(403);
        var response = await HostRpc(id, new("host." + kind, HasAdminSession: true), tunnel, ct);
        if (!response.Success || response.Inventory is not { } data || !data.Valid(kind))
            return Results.StatusCode(503);
        return Results.Json(data with { SystemId = id }, CorvusJsonSerializerContext.Default.HostInventory);
    }

    internal static async Task<IResult> ControlLinuxTools(string id, HostControl command, HttpContext context,
        IActivityLogRepository audit, ISystemTunnelManager tunnel, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!MatchesLinuxTarget(id, context) || context.Request.Headers["X-System-Id"].Count != 1 || !command.Valid())
            return Results.BadRequest();
        if (!SetupGate.Remote(id) &&
            context.RequestServices?.GetService<SetupAccess>()?.Status.Policy is { Systemd:false })
            return Results.StatusCode(403);
        if (!context.User.IsInRole("admin") || context.User.Identity?.Name is not { } user)
            return Results.StatusCode(403);

        string operation = Guid.NewGuid().ToString("N");
        Task Record(string result) => audit.InsertAsync(new ActivityLogEntry
        {
            Id = $"{operation}:{result}", ActorUsername = user, SystemId = id, Category = "system",
            ActionType = $"host_{command.Action.ToLowerInvariant()}_{result}", TargetResource = command.Target
        });
        await Record("started");
        bool sent = false;
        try
        {
            ct.ThrowIfCancellationRequested();
            sent = (await HostRpc(id, new("host.control", HasAdminSession: true, Control: command), tunnel, ct)).Success;
        }
        finally { await Record(sent ? "sent" : "unconfirmed"); }
        return sent ? Results.Json(new GenericApiResponse(true, "OK"), CorvusJsonSerializerContext.Default.GenericApiResponse)
            : Results.StatusCode(409);
    }
}
