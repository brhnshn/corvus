using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using Corvus.Api.Models;
using Corvus.Api.Models.Systems;

namespace Corvus.Api.Services.Systems;

// One bounded terminal per authenticated agent connection. Never resolve a replacement
// connection for an existing session, even if the same system reconnects immediately.
internal sealed class TerminalSession(ISystemTunnelManager tunnels, string target, TunnelConnection connection)
{
    private readonly Channel<TerminalFrame> _output = Channel.CreateBounded<TerminalFrame>(32);
    internal readonly string Id = Guid.NewGuid().ToString("N");
    internal ChannelReader<TerminalFrame> Output => _output.Reader;

    internal bool Attach() => tunnels.GetConnection(target) == connection
        && Interlocked.CompareExchange(ref connection.Terminal, this, null) == null;

    internal void Stop() => _output.Writer.TryComplete();
    internal void Detach()
    {
        Stop();
        Interlocked.CompareExchange(ref connection.Terminal, null, this);
    }

    internal void Receive(TerminalFrame frame)
    {
        if (frame.Session != Id) return;
        if (!frame.Valid() || frame.Kind is not ("ready" or "data") || !_output.Writer.TryWrite(frame)) Stop();
    }

    internal async Task SendAsync(TerminalFrame frame, CancellationToken ct)
    {
        if (frame.Session != Id || !frame.Valid()) throw new InvalidDataException();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new AgentTunnelMessage("terminal", null, null, Terminal: frame),
            CorvusJsonSerializerContext.Default.AgentTunnelMessage);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        await connection.SendLock.WaitAsync(timeout.Token);
        try
        {
            if (connection.Terminal != this || tunnels.GetConnection(target) != connection) throw new IOException();
            await connection.Socket.SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, true, timeout.Token);
        }
        finally { connection.SendLock.Release(); }
    }
}
