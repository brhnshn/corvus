using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Corvus.Api.Models;
using Corvus.Api.Models.Systems;

namespace Corvus.Api.Services.Systems;

public interface ISystemTunnelManager
{
    void RegisterTunnel(string systemId, WebSocket socket);
    void UnregisterTunnel(string systemId, WebSocket socket);
    bool IsConnected(string systemId);
    Task<DockerRpcResponse> SendDockerRequestAsync(string systemId, DockerRpcRequest request, TimeSpan? timeout = null);
    void HandleRpcResponse(string systemId, WebSocket socket, string correlationId, DockerRpcResponse response);
    Task SendRawBinaryAsync(string systemId, ReadOnlyMemory<byte> binaryPayload);
    WebSocket? GetActiveSocket(string systemId);
    TunnelConnection? GetConnection(string systemId) => null;
}

public sealed class TunnelConnection
{
    public WebSocket Socket { get; }
    internal TerminalSession? Terminal;
    internal ConcurrentDictionary<string, TaskCompletionSource<DockerRpcResponse>> Pending { get; } = new();
    public SemaphoreSlim Capacity { get; } = new(16, 16);
    public SemaphoreSlim Worker { get; } = new(1, 1);
    public SemaphoreSlim SendLock { get; } = new(1, 1);

    public TunnelConnection(WebSocket socket)
    {
        Socket = socket;
    }
}

public class SystemTunnelManager : ISystemTunnelManager
{
    private static readonly TimeSpan DefaultRpcTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DefaultSendTimeout = TimeSpan.FromSeconds(10);

    private readonly ConcurrentDictionary<string, TunnelConnection> _connections = new();
    private readonly ILogger<SystemTunnelManager> _logger;

    public SystemTunnelManager(ILogger<SystemTunnelManager> logger)
    {
        _logger = logger;
    }

    public void RegisterTunnel(string systemId, WebSocket socket)
    {
        var newConn = new TunnelConnection(socket);
        _connections.AddOrUpdate(systemId, newConn, (_, old) =>
        {
            old.Terminal?.Stop();
            if (old.Socket != socket && old.Socket.State == WebSocketState.Open)
            {
                try { old.Socket.Abort(); } catch { }
            }
            return newConn;
        });
        _logger.LogInformation("System tunnel registered for system: {SystemId}", 
            Corvus.Api.Utils.SecuritySanitizer.SanitizeLog(systemId));
    }

    public void UnregisterTunnel(string systemId, WebSocket socket)
    {
        if (_connections.TryGetValue(systemId, out var current) && current.Socket == socket)
        {
            if (!_connections.TryRemove(new KeyValuePair<string, TunnelConnection>(systemId, current))) return;
            current.Terminal?.Stop();
            _logger.LogInformation("System tunnel unregistered for system: {SystemId}", 
                Corvus.Api.Utils.SecuritySanitizer.SanitizeLog(systemId));
        }
    }

    public bool IsConnected(string systemId)
    {
        return _connections.TryGetValue(systemId, out var conn) && conn.Socket.State == WebSocketState.Open;
    }

    public TunnelConnection? GetConnection(string systemId) =>
        _connections.TryGetValue(systemId, out var conn) && conn.Socket.State == WebSocketState.Open ? conn : null;

    public WebSocket? GetActiveSocket(string systemId)
    {
        if (_connections.TryGetValue(systemId, out var conn) && conn.Socket.State == WebSocketState.Open)
        {
            return conn.Socket;
        }
        return null;
    }

    public async Task<DockerRpcResponse> SendDockerRequestAsync(string systemId, DockerRpcRequest request, TimeSpan? timeout = null)
    {
        if (!IsConnected(systemId) || !_connections.TryGetValue(systemId, out var conn) ||
            !Mcp.McpTarget.Matches(systemId, conn))
        {
            return new DockerRpcResponse(Success: false, Message: "System is offline or tunnel is closed.");
        }

        var budget = timeout is { TotalMilliseconds: > 0 } value ? value : DefaultRpcTimeout;
        if (!conn.Capacity.Wait(0)) return new(false, "Agent command queue is full.");
        var until = DateTimeOffset.UtcNow.Add(budget).ToUnixTimeMilliseconds();
        using var deadline = new CancellationTokenSource(budget);
        string correlationId = Guid.NewGuid().ToString("N");
        bool processing = false, sent = false;
        try
        {
            // This agent runs one command at a time. Expire queued work before transmission.
            await conn.Worker.WaitAsync(deadline.Token);
            processing = true;
            var message = new AgentTunnelMessage("docker_req", correlationId, null,
                request with { ExpiresAtUnixMs = until });
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(message, CorvusJsonSerializerContext.Default.AgentTunnelMessage);
            if (bytes.Length > 1024 * 1024) return new(false, "Agent request is too large.");
            var tcs = new TaskCompletionSource<DockerRpcResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
            conn.Pending[correlationId] = tcs;
            using var send = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
            send.CancelAfter(DefaultSendTimeout);
            await conn.SendLock.WaitAsync(send.Token);
            try
            {
                if (GetActiveSocket(systemId) != conn.Socket)
                    return new(false, "Agent connection changed.");
                sent = true;
                await conn.Socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, send.Token);
            }
            finally { conn.SendLock.Release(); }
            return await tcs.Task.WaitAsync(deadline.Token);
        }
        catch (OperationCanceledException)
        {
            return new(false, sent ? "Agent response timed out. Operation outcome unknown."
                : "Command timed out before transmission.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Agent command failed: {CorrelationId}", correlationId);
            return new(false, sent ? "Operation outcome unknown." : "Command could not be sent.");
        }
        finally
        {
            conn.Pending.TryRemove(correlationId, out _);
            if (processing) conn.Worker.Release();
            conn.Capacity.Release();
        }
    }

    public void HandleRpcResponse(string systemId, WebSocket socket, string correlationId, DockerRpcResponse response)
    {
        // A correlation ID alone must never complete a request from another node or a replaced connection.
        if (_connections.TryGetValue(systemId, out var connection) && connection.Socket == socket &&
            connection.Pending.TryRemove(correlationId, out var tcs))
        {
            tcs.TrySetResult(response);
        }
    }

    public async Task SendRawBinaryAsync(string systemId, ReadOnlyMemory<byte> binaryPayload)
    {
        if (_connections.TryGetValue(systemId, out var conn) && conn.Socket.State == WebSocketState.Open)
        {
            using var sendCts = new CancellationTokenSource(DefaultSendTimeout);
            try
            {
                await conn.SendLock.WaitAsync(sendCts.Token);
                try
                {
                    if (conn.Socket.State == WebSocketState.Open && Mcp.McpTarget.Matches(systemId, conn))
                    {
                        await conn.Socket.SendAsync(binaryPayload, WebSocketMessageType.Binary, true, sendCts.Token);
                    }
                }
                finally
                {
                    conn.SendLock.Release();
                }
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("Binary tunnel send timed out for system: {SystemId}",
                    Corvus.Api.Utils.SecuritySanitizer.SanitizeLog(systemId));
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Binary tunnel send failed for system: {SystemId}",
                    Corvus.Api.Utils.SecuritySanitizer.SanitizeLog(systemId));
            }
        }
    }
}
