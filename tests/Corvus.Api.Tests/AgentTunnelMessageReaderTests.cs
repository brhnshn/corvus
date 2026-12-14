using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Corvus.Agent.Models;
using Corvus.Agent.Services;
using Xunit;

namespace Corvus.Api.Tests;

// Ajan, 64 KB alım tamponundan büyük hub mesajlarını parça parça almalı ve EndOfMessage'a kadar birleştirmeli
public class AgentTunnelMessageReaderTests
{
    // Gerçek ClientWebSocket gibi davranır: mesaj tampondan büyükse EndOfMessage=false ile parça parça döner
    private sealed class ScriptedWebSocket : WebSocket
    {
        private readonly Queue<(byte[] Data, WebSocketMessageType Type)> _messages = new();
        private byte[]? _current;
        private WebSocketMessageType _currentType;
        private int _offset;

        public void Enqueue(byte[] data, WebSocketMessageType type = WebSocketMessageType.Text) => _messages.Enqueue((data, type));

        public override WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override WebSocketState State => WebSocketState.Open;
        public override string? SubProtocol => null;
        public override void Abort() { }
        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) => Task.CompletedTask;
        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) => Task.CompletedTask;
        public override void Dispose() { }
        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken) => Task.CompletedTask;

        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
        {
            if (_current == null)
            {
                if (_messages.Count == 0)
                {
                    return Task.FromResult(new WebSocketReceiveResult(0, WebSocketMessageType.Close, true));
                }

                (_current, _currentType) = _messages.Dequeue();
                _offset = 0;
            }

            int count = Math.Min(buffer.Count, _current.Length - _offset);
            Array.Copy(_current, _offset, buffer.Array!, buffer.Offset, count);
            _offset += count;
            bool end = _offset >= _current.Length;
            var type = _currentType;
            if (end)
            {
                _current = null;
            }

            return Task.FromResult(new WebSocketReceiveResult(count, type, end));
        }
    }

    private static byte[] DockerRequestJson(int fileContentLength)
    {
        var msg = new AgentTunnelMessage(
            Type: "docker_req",
            CorrelationId: "corr-1",
            Telemetry: null,
            DockerReq: new DockerRpcRequest(Action: "compose.save", ProjectName: "stack", FileContent: new string('a', fileContentLength)));
        return JsonSerializer.SerializeToUtf8Bytes(msg, AgentJsonSerializerContext.Default.AgentTunnelMessage);
    }

    // Kök neden kanıtı: v1.6.24 ajanı EndOfMessage'a bakmadan ilk parçayı JSON olarak çözüyordu
    [Fact]
    public async Task First_fragment_alone_is_not_valid_json()
    {
        var ws = new ScriptedWebSocket();
        ws.Enqueue(DockerRequestJson(200 * 1024));
        var buffer = new byte[64 * 1024];

        var first = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);

        Assert.False(first.EndOfMessage);
        Assert.ThrowsAny<JsonException>(() =>
            JsonSerializer.Deserialize(Encoding.UTF8.GetString(buffer, 0, first.Count), AgentJsonSerializerContext.Default.AgentTunnelMessage));
    }

    [Fact]
    public async Task Message_larger_than_buffer_is_reassembled()
    {
        var ws = new ScriptedWebSocket();
        byte[] payload = DockerRequestJson(200 * 1024);
        ws.Enqueue(payload);
        using var assembly = new MemoryStream();

        var result = await TunnelMessageReader.ReceiveAsync(ws, new byte[64 * 1024], assembly, CancellationToken.None);

        Assert.Equal(TunnelReceiveStatus.Text, result.Status);
        var msg = JsonSerializer.Deserialize(result.Text!, AgentJsonSerializerContext.Default.AgentTunnelMessage);
        Assert.Equal("corr-1", msg!.CorrelationId);
        Assert.Equal(200 * 1024, msg.DockerReq!.FileContent!.Length);
    }

    [Fact]
    public async Task Consecutive_messages_do_not_leak_into_each_other()
    {
        var ws = new ScriptedWebSocket();
        ws.Enqueue(DockerRequestJson(150 * 1024));
        ws.Enqueue(Encoding.UTF8.GetBytes("{\"type\":\"ping\",\"correlationId\":null,\"telemetry\":null}"));
        using var assembly = new MemoryStream();
        var buffer = new byte[64 * 1024];

        var first = await TunnelMessageReader.ReceiveAsync(ws, buffer, assembly, CancellationToken.None);
        var second = await TunnelMessageReader.ReceiveAsync(ws, buffer, assembly, CancellationToken.None);

        Assert.Equal(TunnelReceiveStatus.Text, first.Status);
        Assert.Equal(TunnelReceiveStatus.Text, second.Status);
        Assert.StartsWith("{\"type\":\"ping\"", second.Text);
    }

    [Fact]
    public async Task Message_over_limit_is_reported_as_too_big()
    {
        var ws = new ScriptedWebSocket();
        ws.Enqueue(new byte[TunnelMessageReader.MaxMessageBytes + 1]);
        using var assembly = new MemoryStream();

        var result = await TunnelMessageReader.ReceiveAsync(ws, new byte[64 * 1024], assembly, CancellationToken.None);

        Assert.Equal(TunnelReceiveStatus.TooBig, result.Status);
    }

    [Fact]
    public async Task Fragmented_binary_message_is_skipped_without_buffering()
    {
        var ws = new ScriptedWebSocket();
        ws.Enqueue(new byte[TunnelMessageReader.MaxMessageBytes * 2], WebSocketMessageType.Binary);
        ws.Enqueue(Encoding.UTF8.GetBytes("{}"));
        using var assembly = new MemoryStream();
        var buffer = new byte[64 * 1024];

        var first = await TunnelMessageReader.ReceiveAsync(ws, buffer, assembly, CancellationToken.None);
        var second = await TunnelMessageReader.ReceiveAsync(ws, buffer, assembly, CancellationToken.None);
        var third = await TunnelMessageReader.ReceiveAsync(ws, buffer, assembly, CancellationToken.None);

        Assert.Equal(TunnelReceiveStatus.Ignored, first.Status);
        Assert.Equal(TunnelReceiveStatus.Text, second.Status);
        Assert.Equal("{}", second.Text);
        Assert.Equal(TunnelReceiveStatus.Closed, third.Status);
    }

    [Fact]
    public void Oversized_rpc_response_is_replaced_with_error_that_fits_hub_limit()
    {
        var hugeLogs = Enumerable.Range(0, 20_000).Select(i => $"line {i} " + new string('x', 80)).ToList();

        byte[] bytes = AgentTunnelClient.SerializeRpcResponse("corr-9", new DockerRpcResponse(Success: true, Logs: hugeLogs));

        Assert.True(bytes.Length <= TunnelMessageReader.MaxMessageBytes);
        var msg = JsonSerializer.Deserialize(bytes, AgentJsonSerializerContext.Default.AgentTunnelMessage);
        Assert.Equal("corr-9", msg!.CorrelationId);
        Assert.False(msg.DockerRes!.Success);
        Assert.Contains("too large", msg.DockerRes.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Normal_rpc_response_is_sent_unchanged()
    {
        byte[] bytes = AgentTunnelClient.SerializeRpcResponse("corr-2", new DockerRpcResponse(Success: true, Logs: ["a", "b"]));

        var msg = JsonSerializer.Deserialize(bytes, AgentJsonSerializerContext.Default.AgentTunnelMessage);
        Assert.True(msg!.DockerRes!.Success);
        Assert.Equal(["a", "b"], msg.DockerRes.Logs);
    }
}
