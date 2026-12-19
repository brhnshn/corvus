using System.Text.Json;
using Corvus.Api.Data;
using Corvus.Api.Models;
using Corvus.Api.Models.Systems;
using Corvus.Api.Services;
using Corvus.Api.Services.Systems;

namespace Corvus.Api.Endpoints;

public static partial class SystemsEndpoints
{
    internal static async Task<IResult> ManageFilesAsync(string id, HttpContext context,
        IAuthService auth, ISystemTunnelManager tunnels, IActivityLogRepository audit, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!auth.IsAuthEnabled || !context.User.IsInRole("admin") || context.User.Identity?.Name is not { } actor)
            return Results.StatusCode(403);
        if (context.Request.Headers["X-System-Id"].Count != 1 || ComposeEndpoints.Target(context.Request) != id) return Results.BadRequest();
        if (!context.Request.HasJsonContentType()) return Results.StatusCode(415);
        const int max = 400000;
        if (context.Request.ContentLength > max) return Results.StatusCode(413);
        var payload = new byte[context.Request.ContentLength is long length ? (int)length : max + 1];
        int count = await context.Request.Body.ReadAtLeastAsync(payload, payload.Length, false, ct);
        if (count > max) return Results.StatusCode(413);
        FileCommand? command;
        try { command = JsonSerializer.Deserialize(payload.AsSpan(0, count), FileWire.Default.FileCommand); }
        catch (JsonException) { return Results.BadRequest(); }
        if (command == null || !command.Valid()) return Results.BadRequest();
        if (id != "local-host" && !tunnels.IsConnected(id)) return Results.StatusCode(503);

        string operation = Guid.NewGuid().ToString("N");
        Task Record(string status) => audit.InsertAsync(new ActivityLogEntry
        {
            Id = $"{operation}:{status}", ActorUsername = actor, SystemId = id, Category = "files",
            ActionType = $"files_{command.Operation}_{status}",
            TargetResource = $"{command.Directory}/{command.Name}" + (command.NewName == null ? "" : " → " + command.NewName)
        });
        bool track = command.Operation != "list";
        if (track) await Record("started");
        bool ok = false;
        try
        {
            ct.ThrowIfCancellationRequested();
            var req = new DockerRpcRequest("files.manage", HasAdminSession: true,
                FileContent: JsonSerializer.Serialize(command, FileWire.Default.FileCommand));
            var reply = id == "local-host" ? ManagedFiles.Rpc(req, ct) :
                await tunnels.SendDockerRequestAsync(id, req, TimeSpan.FromSeconds(12)).WaitAsync(ct);
            if (!reply.Success) return Results.StatusCode(reply.Message == "conflict" ? 409 : 503);
            if (reply.FileContent is not { Length: <= 600000 } json ||
                JsonSerializer.Deserialize(json, FileWire.Default.ManagedPage) is not { } data || !data.Valid(command))
                return Results.StatusCode(502);
            ok = true;
            return Results.Json(data with { SystemId = id }, FileWire.Default.ManagedPage);
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return Results.StatusCode(502); }
        finally { if (track) await Record(ok ? "completed" : "unconfirmed"); }
    }
}
