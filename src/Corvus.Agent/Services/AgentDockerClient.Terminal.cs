using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Corvus.Agent.Models;

namespace Corvus.Agent.Services;

public partial class AgentDockerClient
{
    internal static bool TerminalEnabled => !DockerReadOnly && string.Equals(Environment.GetEnvironmentVariable("CORVUS_ALLOW_TERMINAL"),
        "true", StringComparison.OrdinalIgnoreCase);

    // The Docker daemon supplies the PTY. No process is launched on the agent host.
    internal async Task RunTerminalAsync(TerminalFrame open, Func<TerminalFrame, CancellationToken, Task> send,
        ChannelReader<TerminalFrame> input, CancellationToken ct)
    {
        if (!TerminalEnabled || !open.Valid() || open.Kind != "open") return;
        using var setup = CancellationTokenSource.CreateLinkedTokenSource(ct);
        setup.CancelAfter(TimeSpan.FromSeconds(10));
        using var http = NewDockerClient();
        string[] shells = open.Shell == "auto" ? ["/bin/sh", "/bin/bash", "/bin/ash"] : [open.Shell!];
        foreach (var shell in shells)
        {
            // Only the fixed shell allowlist above is interpolated into Docker's single-argument Cmd.
            var body = Encoding.UTF8.GetBytes($$"""
                {"AttachStdin":true,"AttachStdout":true,"AttachStderr":true,"Tty":true,"Env":["TERM=xterm-256color"],"Cmd":["{{shell}}"]}
                """);
            var created = await SendDockerHttpRawAsync("POST", $"/containers/{open.ContainerId}/exec", setup.Token, body);
            using var doc = JsonDocument.Parse(created);
            var id = doc.RootElement.GetProperty("Id").GetString();
            if (!TerminalFrame.FullId(id)) return;
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/exec/{id}/start")
            {
                Content = new StringContent("{\"Detach\":false,\"Tty\":true}", Encoding.UTF8, "application/json")
            };
            request.Headers.Connection.Add("Upgrade");
            request.Headers.Upgrade.Add(new("tcp"));
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, setup.Token);
            if (response.StatusCode != HttpStatusCode.SwitchingProtocols) continue;
            using var stream = await response.Content.ReadAsStreamAsync(setup.Token);
            if (!stream.CanWrite || !stream.CanRead) return;
            await send(new(open.Session, "ready"), setup.Token);
            await RelayAsync(stream, open.Session, input, send, async (cols, rows, token) =>
            {
                await SendDockerHttpRawAsync("POST", $"/exec/{id}/resize?h={rows}&w={cols}", token);
            }, ct);
            return;
        }
    }

    internal static async Task RelayAsync(Stream stream, string session, ChannelReader<TerminalFrame> input,
        Func<TerminalFrame, CancellationToken, Task> send, Func<int, int, CancellationToken, Task> resize, CancellationToken ct)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var cleanup = lifetime.Token.Register(static value => ((Stream)value!).Dispose(), stream);
        var output = CopyOutputAsync(stream, session, send, lifetime.Token);
        var receive = CopyInputAsync(stream, input, resize, lifetime.Token);
        await Task.WhenAny(output, receive);
        lifetime.Cancel();
        try { await Task.WhenAll(output, receive); }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { }
    }

    internal static async Task CopyInputAsync(Stream stream, ChannelReader<TerminalFrame> input,
        Func<int, int, CancellationToken, Task> resize, CancellationToken ct)
    {
        await foreach (var frame in input.ReadAllAsync(ct))
        {
            ct.ThrowIfCancellationRequested();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            if (frame.Kind == "resize") await resize(frame.Cols, frame.Rows, deadline.Token);
            else if (frame.Kind == "data") await stream.WriteAsync(frame.Data!.AsMemory(), deadline.Token);
            else return;
        }
    }

    internal static async Task CopyOutputAsync(Stream stream, string session,
        Func<TerminalFrame, CancellationToken, Task> send, CancellationToken ct)
    {
        var buffer = new byte[8192];
        while (!ct.IsCancellationRequested)
        {
            int count = await stream.ReadAsync(buffer.AsMemory(), ct);
            if (count == 0) break;
            await send(new(session, "data", buffer.AsSpan(0, count).ToArray()), ct);
        }
    }
}
