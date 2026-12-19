using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text.Json;
using Corvus.Api.Services;

namespace Corvus.Api.Endpoints;

// SSH profiles are provisioned on the Hub. Browsers never choose a host, key, port or command.
public static class HostTerminalEndpoints
{
    private static readonly ConcurrentDictionary<string, byte> Sessions = new(StringComparer.Ordinal);
    private const string Client = "/usr/bin/ssh";
    internal const int MaxInput = 65536;

    public static void MapHostTerminal(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/systems/{id}/shell").AddEndpointFilter<CorvusAuthFilter>().RequireAdmin();
        group.MapGet("/status", (string id, HttpContext context, IAuthService auth, IConfiguration config) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (!ValidTarget(context.Request, id)) return Results.BadRequest();
            var enabled = Authorized(context, auth) && Profile(config["CORVUS_SSH_DIRECTORY"], id) != null;
            return Results.Content(enabled ? "{\"enabled\":true}" : "{\"enabled\":false}", "application/json");
        });
        group.MapGet("", Open);
    }

    internal static bool ValidTarget(HttpRequest request, string id) =>
        id.Length is > 0 and <= 96 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') &&
        request.Headers["X-System-Id"].Concat(request.Query["systemId"]).All(v => v == id);

    private static bool Authorized(HttpContext context, IAuthService auth) =>
        auth.IsAuthEnabled && context.User.IsInRole("admin");

    internal static ProcessStartInfo? Profile(string? directory, string id)
    {
        if (!OperatingSystem.IsLinux() || !File.Exists(Client) || string.IsNullOrEmpty(directory) ||
            !Path.IsPathFullyQualified(directory) || directory.Any(c => char.IsWhiteSpace(c) || c is '%' or '$' or '\0') ||
            id.Length is < 1 or > 96 || id.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_')) return null;
        try
        {
            var root = Path.Combine(directory, id);
            var key = Path.Combine(root, "key");
            var hosts = Path.Combine(root, "known_hosts");
            var profile = Path.Combine(root, "target.json");
            if (!File.Exists(key) || !File.Exists(hosts) || !File.Exists(profile) || new FileInfo(profile).Length > 4096 ||
                (File.GetUnixFileMode(key) & (UnixFileMode)63) != 0) return null;
            using var data = JsonDocument.Parse(File.ReadAllBytes(profile));
            var obj = data.RootElement;
            if (obj.ValueKind != JsonValueKind.Object || obj.EnumerateObject().Count() != 3 ||
                !obj.TryGetProperty("port", out var number) || !number.TryGetInt32(out var port) || port is < 1 or > 65535 ||
                !obj.TryGetProperty("host", out var name) || name.GetString() is not { Length: > 0 and <= 253 } host ||
                !obj.TryGetProperty("user", out var account) || account.GetString() is not { Length: > 0 and <= 64 } user ||
                !char.IsAsciiLetterOrDigit(user[0]) || user.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.')) ||
                host.StartsWith('-') || host.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '.' or ':')) ||
                Uri.CheckHostName(host) == UriHostNameType.Unknown) return null;
            var process = new ProcessStartInfo(Client) {
                UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
                RedirectStandardError = true, WorkingDirectory = "/",
            };
            process.Environment.Clear();
            process.Environment["TERM"] = "xterm-256color";
            process.Environment["LANG"] = "C.UTF-8";
            foreach (var arg in new[] { "-F", "/dev/null", "-tt", "-oBatchMode=yes", "-oIdentitiesOnly=yes",
                "-oIdentityAgent=none", "-oStrictHostKeyChecking=yes", "-oCheckHostIP=no",
                "-oGlobalKnownHostsFile=/dev/null", "-oUpdateHostKeys=no", "-oHostKeyAlias=corvus-" + id,
                "-oUserKnownHostsFile=" + hosts, "-oClearAllForwardings=yes", "-oForwardAgent=no", "-oForwardX11=no",
                "-oEscapeChar=none", "-oConnectTimeout=10", "-oServerAliveInterval=30", "-oServerAliveCountMax=2",
                "-i", key, "-p", port.ToString(System.Globalization.CultureInfo.InvariantCulture), "-l", user, "--", host })
                process.ArgumentList.Add(arg);
            return process;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        { return null; }
    }

    private static async Task<IResult> Open(string id, HttpContext context, IAuthService auth,
        IConfiguration config, IActivityLogService activity)
    {
        if (!ValidTarget(context.Request, id)) return Results.BadRequest();
        if (!Authorized(context, auth) || !ContainersEndpoints.ValidTerminalOrigin(context.Request))
            return Results.StatusCode(403);
        if (!context.WebSockets.IsWebSocketRequest) return Results.BadRequest();
        var profile = Profile(config["CORVUS_SSH_DIRECTORY"], id);
        if (profile == null) return Results.StatusCode(403);
        if (!Sessions.TryAdd(id, 0)) return Results.StatusCode(409);
        using var process = new Process { StartInfo = profile };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        timeout.CancelAfter(TimeSpan.FromMinutes(30));
        var name = context.User.Identity?.Name ?? "admin";
        var started = false;
        try
        {
            if (!(started = process.Start())) return Results.StatusCode(503);
            using var browser = await context.WebSockets.AcceptWebSocketAsync();
            activity.Log(name, "host_terminal_open", "system", id, systemId: id);
            var ct = timeout.Token;
            // Do not send diagnostics, host paths or terminal contents to the application log.
            var drain = process.StandardError.BaseStream.CopyToAsync(Stream.Null, ct);
            var input = PumpInput(browser, process.StandardInput.BaseStream, ct);
            var output = PumpOutput(process.StandardOutput.BaseStream, browser, ct);
            await Task.WhenAny(input, output);
            timeout.Cancel();
            await Task.WhenAll(input, output, drain);
            return Results.Empty;
        }
        catch (Exception ex) when (ex is IOException or WebSocketException or OperationCanceledException
            or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return context.Response.HasStarted ? Results.Empty : Results.StatusCode(502);
        }
        finally
        {
            timeout.Cancel();
            try
            {
                if (started)
                {
                    if (!process.HasExited) process.Kill();
                    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2));
                    activity.Log(name, "host_terminal_close", "system", id, systemId: id);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or TimeoutException) { }
            finally { Sessions.TryRemove(id, out _); }
        }
    }

    private static async Task PumpInput(WebSocket browser, Stream shell, CancellationToken ct)
    {
        var buffer = new byte[8192];
        using var input = new TerminalInput();
        var length = 0;
        while (!ct.IsCancellationRequested)
        {
            var frame = await browser.ReceiveAsync(buffer.AsMemory(), ct);
            if (frame.MessageType == WebSocketMessageType.Close) return;
            length += frame.Count;
            if (length > MaxInput) throw new IOException("Input too large");
            await input.PushAsync(buffer.AsMemory(0, frame.Count), frame.MessageType, frame.EndOfMessage,
                shell, (_, _) => Task.FromResult(false), ct);
            if (frame.EndOfMessage) length = 0;
        }
    }

    private static async Task PumpOutput(Stream shell, WebSocket browser, CancellationToken ct)
    {
        var buffer = new byte[8192];
        int count;
        while ((count = await shell.ReadAsync(buffer.AsMemory(), ct)) > 0)
        {
            using var write = CancellationTokenSource.CreateLinkedTokenSource(ct);
            write.CancelAfter(TimeSpan.FromSeconds(10));
            await browser.SendAsync(buffer.AsMemory(0, count), WebSocketMessageType.Binary, true, write.Token);
        }
    }
}
