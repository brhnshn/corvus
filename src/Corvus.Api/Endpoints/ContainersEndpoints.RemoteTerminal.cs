using System.Net.WebSockets;
using System.Threading.Channels;
using Corvus.Api.Models.Systems;
using Corvus.Api.Services;
using Corvus.Api.Services.Systems;

namespace Corvus.Api.Endpoints;

public static partial class ContainersEndpoints
{
    internal static bool ValidTerminalOrigin(HttpRequest request)
    {
        var origin = request.Headers.Origin;
        return origin.Count == 1 && Uri.TryCreate(origin[0], UriKind.Absolute, out var value)
            && value.Scheme is "http" or "https" && value.UserInfo.Length == 0
            && value.PathAndQuery == "/" && value.Fragment.Length == 0
            && value.Scheme == request.Scheme
            && string.Equals(value.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase);
    }

    internal static async Task<IResult> RemoteTerminalAsync(string target, string id, string shell,
        HttpContext context, IAuthService auth, ISystemTunnelManager tunnels, IActivityLogService? activity)
    {
        if (!auth.IsAuthEnabled || !context.User.IsInRole("admin") ||
            !ValidTerminalOrigin(context.Request)) return Results.StatusCode(403);
        if (shell == "") shell = "auto";
        if (!TerminalFrame.FullId(id) || !TerminalFrame.AllowedShell(shell)) return Results.BadRequest();
        var connection = tunnels.GetConnection(target);
        if (connection == null) return Results.StatusCode(503);
        var session = new TerminalSession(tunnels, target, connection);
        if (!session.Attach()) return Results.StatusCode(409);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        lifetime.CancelAfter(TerminalFrame.Lifetime);
        bool opening = false;
        try
        {
            var caps = await tunnels.SendDockerRequestAsync(target, new DockerRpcRequest("systemd.capabilities"),
                TimeSpan.FromSeconds(6)).WaitAsync(lifetime.Token);
            if (tunnels.GetConnection(target) != connection) return Results.StatusCode(503);
            if (!caps.Success || caps.Capabilities == null) return Results.StatusCode(501);
            if (!caps.Capabilities.Docker || !caps.Capabilities.Terminal) return Results.StatusCode(403);
            using var setup = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            setup.CancelAfter(TimeSpan.FromSeconds(12));
            opening = true;
            await session.SendAsync(new(session.Id, "open", ContainerId: id, Shell: shell), setup.Token);
            var first = await session.Output.ReadAsync(setup.Token);
            if (first.Kind != "ready" || tunnels.GetConnection(target) != connection) return Results.StatusCode(502);
            using var browser = await context.WebSockets.AcceptWebSocketAsync();
            activity?.Log(context.User.Identity?.Name ?? "admin", "container_terminal", "container", id, systemId: target);
            var output = SendOutputAsync(session, browser, lifetime.Token);
            var input = ReceiveInputAsync(session, browser, lifetime.Token);
            await Task.WhenAny(input, output);
            lifetime.Cancel();
            await Task.WhenAll(input, output);
            return Results.Empty;
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or WebSocketException
            or InvalidDataException or ChannelClosedException or InvalidOperationException)
        {
            return context.Response.HasStarted ? Results.Empty : Results.StatusCode(502);
        }
        finally
        {
            lifetime.Cancel();
            if (opening)
            {
                using var close = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                try { await session.SendAsync(new(session.Id, "close"), close.Token); }
                catch (Exception) { /* A lost connection also disposes the agent session. */ }
            }
            session.Detach();
        }
    }

    private static async Task SendOutputAsync(TerminalSession session, WebSocket browser, CancellationToken ct)
    {
        await foreach (var frame in session.Output.ReadAllAsync(ct))
        {
            if (frame.Kind != "data") throw new InvalidDataException();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            await browser.SendAsync(frame.Data!.AsMemory(), WebSocketMessageType.Binary, true, deadline.Token);
        }
    }

    private static async Task ReceiveInputAsync(TerminalSession session, WebSocket browser, CancellationToken ct)
    {
        byte[] buffer = new byte[8192];
        using var input = new TerminalInput();
        int size = 0;
        using var binary = new MemoryStream();
        while (!ct.IsCancellationRequested)
        {
            var result = await browser.ReceiveAsync(buffer.AsMemory(), ct);
            if (result.MessageType == WebSocketMessageType.Close) break;
            size += result.Count;
            if (size > TerminalFrame.MaxBytes) throw new InvalidDataException();
            if (result.MessageType == WebSocketMessageType.Binary)
            {
                binary.Write(buffer, 0, result.Count);
                if (!result.EndOfMessage) continue;
                if (size > 0) await session.SendAsync(new(session.Id, "data", binary.ToArray()), ct);
                binary.SetLength(0);
                size = 0;
                continue;
            }
            await input.PushAsync(buffer.AsMemory(0, result.Count), result.MessageType, result.EndOfMessage,
                (bytes, token) => bytes.IsEmpty ? Task.CompletedTask :
                    session.SendAsync(new(session.Id, "data", bytes.ToArray()), token),
                async (cols, rows) =>
                {
                    await session.SendAsync(new(session.Id, "resize", Cols: cols, Rows: rows), ct);
                    return true;
                }, ct);
            if (result.EndOfMessage) size = 0;
        }
    }
}
