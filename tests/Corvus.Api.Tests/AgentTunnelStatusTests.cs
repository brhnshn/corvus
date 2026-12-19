using System.Net.WebSockets;
using Corvus.Api.Data;
using Corvus.Api.Endpoints;
using Corvus.Api.Models.Systems;
using Corvus.Api.Services.Systems;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Corvus.Api.Tests;

// Ajan yeniden bağlandığında eski tünelin kapanışı yeni tünelin "online" durumunu "degraded" ile ezmemeli
public class AgentTunnelStatusTests : IDisposable
{
    private readonly string _tempDbDir;
    private readonly SystemRepository _repo;

    public AgentTunnelStatusTests()
    {
        _tempDbDir = Path.Combine(Path.GetTempPath(), "corvus_tunnel_status_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDbDir);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Database:DataDir"] = _tempDbDir })
            .Build();
        var dbFactory = new DbConnectionFactory(config);
        DatabaseMigrator.Migrate(dbFactory, NullLogger.Instance);
        _repo = new SystemRepository(dbFactory);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDbDir)) Directory.Delete(_tempDbDir, recursive: true); } catch { }
    }

    private sealed class OpenWebSocket : WebSocket
    {
        public override WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override WebSocketState State => WebSocketState.Open;
        public override string? SubProtocol => null;
        public override void Abort() { }
        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) => Task.CompletedTask;
        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) => Task.CompletedTask;
        public override void Dispose() { }
        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken) =>
            Task.FromResult(new WebSocketReceiveResult(0, WebSocketMessageType.Close, true));
        public TaskCompletionSource<string> Sent { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken)
        {
            using var message = System.Text.Json.JsonDocument.Parse(buffer.AsMemory());
            Sent.TrySetResult(message.RootElement.GetProperty("correlationId").GetString()!);
            return Task.CompletedTask;
        }
    }

    private async Task CreateOnlineSystemAsync(string id)
    {
        string now = DateTime.UtcNow.ToString("o");
        await _repo.CreateAsync(new SystemEntity { Id = id, Name = id, Status = "online", CreatedAt = now, UpdatedAt = now, LastSeenAt = now });
    }

    [Fact]
    public async Task RpcReplyMustMatchTargetAndOriginatingConnection()
    {
        var manager = new SystemTunnelManager(NullLogger<SystemTunnelManager>.Instance);
        using var nodeA = new OpenWebSocket();
        using var nodeB = new OpenWebSocket();
        using var replaced = new OpenWebSocket();
        manager.RegisterTunnel("a", replaced);
        manager.RegisterTunnel("a", nodeA);
        manager.RegisterTunnel("b", nodeB);
        var pending = manager.SendDockerRequestAsync("a", new("systemd.capabilities"), TimeSpan.FromSeconds(3));
        var id = await nodeA.Sent.Task.WaitAsync(TimeSpan.FromSeconds(2));
        manager.HandleRpcResponse("b", nodeB, id, new(true, "wrong node"));
        manager.HandleRpcResponse("a", replaced, id, new(true, "old connection"));
        Assert.False(pending.IsCompleted);
        manager.HandleRpcResponse("a", nodeA, id, new(true, "selected"));
        Assert.Equal("selected", (await pending).Message);
    }

    [Fact]
    public async Task Closing_replaced_tunnel_keeps_new_tunnel_online()
    {
        await CreateOnlineSystemAsync("sys-reconnect");
        var manager = new SystemTunnelManager(NullLogger<SystemTunnelManager>.Instance);
        var oldSocket = new OpenWebSocket();
        var newSocket = new OpenWebSocket();
        manager.RegisterTunnel("sys-reconnect", oldSocket);
        manager.RegisterTunnel("sys-reconnect", newSocket);

        // Eski bağlantının finally bloğu, yeni tünel kaydedildikten sonra çalışır
        manager.UnregisterTunnel("sys-reconnect", oldSocket);
        await AgentTunnelEndpoints.MarkClosedIfNotReplacedAsync("sys-reconnect", manager, _repo);

        Assert.Equal("online", (await _repo.GetByIdAsync("sys-reconnect"))!.Status);
    }

    [Fact]
    public async Task Closing_the_only_tunnel_marks_system_degraded()
    {
        await CreateOnlineSystemAsync("sys-closed");
        var manager = new SystemTunnelManager(NullLogger<SystemTunnelManager>.Instance);
        var socket = new OpenWebSocket();
        manager.RegisterTunnel("sys-closed", socket);

        manager.UnregisterTunnel("sys-closed", socket);
        await AgentTunnelEndpoints.MarkClosedIfNotReplacedAsync("sys-closed", manager, _repo);

        Assert.Equal("degraded", (await _repo.GetByIdAsync("sys-closed"))!.Status);
    }
}
