using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http.Features;

namespace Corvus.Api.Mcp;

// Server-side adapter for the existing terminal pumps. Sessions do not expose
// another listening socket or forward arbitrary WebSocket URLs.
internal sealed class McpTerminal : WebSocket, IHttpWebSocketFeature
{
    private readonly Channel<byte[]> input = Channel.CreateBounded<byte[]>(16);
    private readonly Channel<byte[]> output = Channel.CreateBounded<byte[]>(32);
    private volatile WebSocketState state = WebSocketState.Connecting;
    public bool IsWebSocketRequest => true;
    public override WebSocketState State => state;
    public override string? SubProtocol => null;
    public override WebSocketCloseStatus? CloseStatus => state == WebSocketState.Closed ? WebSocketCloseStatus.NormalClosure : null;
    public override string? CloseStatusDescription => null;
    public Task<WebSocket> AcceptAsync(WebSocketAcceptContext context)
    {
        state = WebSocketState.Open;
        return Task.FromResult<WebSocket>(this);
    }

    public bool Input(string text) => State == WebSocketState.Open &&
        Encoding.UTF8.GetByteCount(text) is > 0 and <= 4096 && input.Writer.TryWrite(Encoding.UTF8.GetBytes(text));
    public JsonObject Read()
    {
        using var data = new MemoryStream();
        while (data.Length < 32768 && output.Reader.TryRead(out var block)) data.Write(block);
        var span = data.GetBuffer().AsSpan(0,(int)data.Length);
        return new() { ["state"]=State.ToString(), ["text"]=Encoding.UTF8.GetString(span),
            ["base64"]=Convert.ToBase64String(span), ["more"]=output.Reader.TryPeek(out _) };
    }
    public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken token)
    {
        while (await input.Reader.WaitToReadAsync(token))
        {
            if (!input.Reader.TryRead(out var bytes)) continue;
            if (bytes.Length > buffer.Count) throw new IOException("Frame too large");
            bytes.CopyTo(buffer.AsSpan());
            return new(bytes.Length,WebSocketMessageType.Text,true);
        }
        return new(0,WebSocketMessageType.Close,true);
    }
    public override async Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType type, bool last, CancellationToken token)
    {
        if (buffer.Count > 65536 || !output.Writer.TryWrite(buffer.ToArray()))
        {
            Abort();
            throw new IOException("Terminal output capacity exceeded");
        }
        await Task.CompletedTask;
    }
    public override Task CloseAsync(WebSocketCloseStatus status,string? description,CancellationToken token)
    { Dispose(); return Task.CompletedTask; }
    public override Task CloseOutputAsync(WebSocketCloseStatus status,string? description,CancellationToken token)
        => CloseAsync(status,description,token);
    public override void Abort() => Dispose();
    public override void Dispose()
    {
        state = WebSocketState.Closed;
        input.Writer.TryComplete();
        output.Writer.TryComplete();
    }
}
