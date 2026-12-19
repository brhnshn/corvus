using System.Threading.Channels;
using Corvus.Agent.Models;

namespace Corvus.Agent.Services;

// Owned by a single RunReceiveLoopAsync invocation. A reconnect cannot inherit an exec stream.
internal sealed class AgentTerminal(AgentDockerClient? docker,
    Func<TerminalFrame, CancellationToken, Task> send, CancellationToken connection) : IAsyncDisposable
{
    private Channel<TerminalFrame>? _input;
    private CancellationTokenSource? _lifetime;
    private Task _worker = Task.CompletedTask;
    private string? _session;

    internal async Task ReceiveAsync(TerminalFrame frame)
    {
        if (frame.Kind == "open" && frame.Valid())
        {
            if (docker == null || !AgentDockerClient.TerminalEnabled || !_worker.IsCompleted)
            {
                await send(new(frame.Session, "close"), connection);
                return;
            }
            _lifetime?.Dispose();
            _lifetime = CancellationTokenSource.CreateLinkedTokenSource(connection);
            _lifetime.CancelAfter(TerminalFrame.Lifetime);
            _session = frame.Session;
            _input = Channel.CreateBounded<TerminalFrame>(16);
            _worker = ServeAsync(docker, frame, _input.Reader, _lifetime.Token);
            return;
        }
        if (_session == null || frame.Session != _session || _worker.IsCompleted) return;
        if (!frame.Valid() || frame.Kind is not ("data" or "resize") || !_input!.Writer.TryWrite(frame))
            _lifetime!.Cancel();
    }

    private async Task ServeAsync(AgentDockerClient client, TerminalFrame open, ChannelReader<TerminalFrame> reader,
        CancellationToken ct)
    {
        try { await client.RunTerminalAsync(open, send, reader, ct); }
        catch (Exception) { /* Never log PTY contents or Docker diagnostics. */ }
        if (!connection.IsCancellationRequested)
        {
            try { await send(new(open.Session, "close"), connection); }
            catch (Exception) { }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _lifetime?.Cancel();
        await _worker;
        _lifetime?.Dispose();
    }
}
