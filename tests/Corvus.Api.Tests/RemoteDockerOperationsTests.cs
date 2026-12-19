using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using Corvus.Api.Endpoints;
using Corvus.Api.Models;
using Corvus.Api.Models.Systems;
using Corvus.Api.Services.Systems;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using AgentModels = Corvus.Agent.Models;
using AgentDocker = Corvus.Agent.Services.AgentDockerClient;

namespace Corvus.Api.Tests;

public sealed class RemoteDockerOperationsTests
{
    private static readonly string Id = new('a', 64);

    [Theory]
    [InlineData("https://dashboard.test", true)]
    [InlineData("http://dashboard.test", false)]
    [InlineData("https://dashboard.test:444", false)]
    [InlineData("https://other.test", false)]
    [InlineData("https://user@dashboard.test", false)]
    [InlineData("null", false)]
    [InlineData("", false)]
    public void RemoteTerminalRequiresSameOrigin(string origin, bool allowed)
    {
        var request = new DefaultHttpContext().Request;
        request.Scheme = "https";
        request.Host = new HostString("dashboard.test");
        request.Headers.Origin = origin;
        Assert.Equal(allowed, ContainersEndpoints.ValidTerminalOrigin(request));
    }

    [Fact]
    public void RoleAndAgentVersionGateOperations()
    {
        var old = new AgentCapabilities(true, true, true, true, true);
        var enabled = old with { Terminal = true, Resources = true };
        foreach (var action in new[] { "docker.terminal", "docker.resources" })
        {
            Assert.DoesNotContain(action, TargetCapabilities.Online("a", old, true).Actions);
            Assert.DoesNotContain(action, TargetCapabilities.Online("a", enabled, false).Actions);
            Assert.DoesNotContain(action, TargetCapabilities.Online("a", enabled, true, true).Actions);
            Assert.Contains(action, TargetCapabilities.Online("a", enabled, true).Actions);
        }
    }

    [Fact]
    public void TerminalWireAllowsOnlyTypedBoundedFrames()
    {
        string session = Guid.NewGuid().ToString("N");
        var frame = new TerminalFrame(session, "open", ContainerId: Id, Shell: "/bin/sh");
        Assert.True(frame.Valid());
        Assert.False((frame with { ContainerId = "name" }).Valid());
        Assert.False((frame with { Shell = "custom" }).Valid());
        Assert.False((frame with { Session = "abc" }).Valid());
        Assert.False((frame with { Data = [1] }).Valid());
        Assert.False(new TerminalFrame(session, "data", new byte[65537]).Valid());
        Assert.False(new TerminalFrame(session, "resize", Cols: 80, Rows: 65536).Valid());
        Assert.False(new TerminalFrame(session, "resize", Cols: 0, Rows: 25).Valid());
        var request = new AgentTunnelMessage("terminal", null, null, Terminal: frame);
        var wire = JsonSerializer.Serialize(request, CorvusJsonSerializerContext.Default.AgentTunnelMessage);
        var received = JsonSerializer.Deserialize(wire, AgentModels.AgentJsonSerializerContext.Default.AgentTunnelMessage);
        Assert.True(received!.Terminal!.Valid());
        Assert.Equal(Id, received.Terminal.ContainerId);
    }

    [Fact]
    public async Task TerminalPumpsPreserveBinaryDataAndResizeOrder()
    {
        string session = Guid.NewGuid().ToString("N");
        var queue = Channel.CreateBounded<AgentModels.TerminalFrame>(4);
        byte[] bytes = [0, 0x1b, 0xff, 0x41];
        queue.Writer.TryWrite(new(session, "data", bytes));
        queue.Writer.TryWrite(new(session, "resize", Cols: 120, Rows: 30));
        queue.Writer.Complete();
        using var stream = new MemoryStream();
        var sizes = new List<(int, int)>();
        await AgentDocker.CopyInputAsync(stream, queue.Reader, (cols, rows, _) =>
        {
            Assert.Equal(bytes, stream.ToArray());
            sizes.Add((cols, rows));
            return Task.CompletedTask;
        }, default);
        Assert.Equal((120, 30), Assert.Single(sizes));
        stream.Position = 0;
        var output = new List<AgentModels.TerminalFrame>();
        await AgentDocker.CopyOutputAsync(stream, session, (frame, _) =>
        {
            output.Add(frame);
            return Task.CompletedTask;
        }, default);
        var msg = new AgentModels.AgentTunnelMessage("terminal", null, null, Terminal: Assert.Single(output));
        var wire = JsonSerializer.Serialize(msg, AgentModels.AgentJsonSerializerContext.Default.AgentTunnelMessage);
        var received = new TelemetryAssembly().Read(System.Text.Encoding.UTF8.GetBytes(wire));
        Assert.Equal(session, received!.Terminal!.Session);
        Assert.Equal(bytes, received.Terminal.Data);
    }

    [Fact]
    public async Task DockerEofDisposesStreamWithoutWaitingForMoreBrowserInput()
    {
        var input = Channel.CreateBounded<AgentModels.TerminalFrame>(1);
        using var stream = new MemoryStream(new byte[] { 1, 2, 3 });
        int sent = 0;
        await AgentDocker.RelayAsync(stream, Guid.NewGuid().ToString("N"), input.Reader,
            (frame, _) => { sent += frame.Data!.Length; return Task.CompletedTask; },
            (_, _, _) => throw new InvalidOperationException(), default).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(3, sent);
        Assert.False(stream.CanRead);
        Assert.False(stream.CanWrite);
    }

    [Theory]
    [InlineData(WebSocketState.Open)]
    [InlineData(WebSocketState.Closed)]
    [InlineData(WebSocketState.Aborted)]
    public async Task TerminalIsBoundToOneLiveConnectionAndCannotSendAfterReconnect(WebSocketState state)
    {
        var manager = new SystemTunnelManager(NullLogger<SystemTunnelManager>.Instance);
        using var old = new SocketStub();
        using var next = new SocketStub();
        manager.RegisterTunnel("a", old);
        var connection = manager.GetConnection("a")!;
        var session = new TerminalSession(manager, "a", connection);
        Assert.True(session.Attach());
        Assert.False(new TerminalSession(manager, "a", connection).Attach());
        session.Receive(new(Guid.NewGuid().ToString("N"), "data", [1]));
        Assert.False(session.Output.TryRead(out _));
        session.Receive(new(session.Id, "ready"));
        Assert.Equal("ready", (await session.Output.ReadAsync()).Kind);
        await session.SendAsync(new(session.Id, "data", [1, 2]), default);
        Assert.Equal(1, old.Sends);
        old.Current = state;
        manager.RegisterTunnel("a", next);
        manager.UnregisterTunnel("a", old);
        await session.Output.Completion.WaitAsync(TimeSpan.FromSeconds(1));
        await Assert.ThrowsAsync<IOException>(() => session.SendAsync(new(session.Id, "data", [3]), default));
        Assert.Equal(0, next.Sends);
        session.Detach();
        Assert.Null(connection.Terminal);
    }

    [Fact]
    public void AgentProjectsOnlyResourceSettingsAndRejectsInvalidChanges()
    {
        byte[] inspect = System.Text.Encoding.UTF8.GetBytes($$"""
        { "Id":"{{Id}}", "Config":{"Env":["private"]},
          "HostConfig":{"NanoCpus":1500000000,"Memory":67108864,"MemorySwap":-1,
            "RestartPolicy":{"Name":"on-failure","MaximumRetryCount":4} } }
        """);
        var limits = AgentDocker.ReadLimits(inspect, Id);
        Assert.Equal(new AgentModels.ResourceLimits(1.5, 64, -1, "on-failure", 4), limits);
        Assert.Throws<InvalidDataException>(() => AgentDocker.ReadLimits(inspect, new string('b', 64)));
        using var payload = JsonDocument.Parse(AgentDocker.UpdatePayload(limits));
        Assert.False(payload.RootElement.TryGetProperty("Config", out _));
        Assert.Equal(1500000000L, payload.RootElement.GetProperty("NanoCpus").GetInt64());
        Assert.Equal(67108864L, payload.RootElement.GetProperty("Memory").GetInt64());
        Assert.Equal(4, payload.RootElement.GetProperty("RestartPolicy").GetProperty("MaximumRetryCount").GetInt32());
        foreach (var invalid in new[] { limits with { MemoryMb = 5 }, limits with { CpuCores = double.NaN },
            limits with { MemoryMb = long.MaxValue }, limits with { RestartPolicy = "private" },
            limits with { MemorySwapMb = 6 }, limits with { MaximumRetryCount = -1 } })
            Assert.Throws<InvalidDataException>(() => AgentDocker.UpdatePayload(invalid));
    }

    [Fact]
    public void UpdatesDoNotResetSwapOrClaimUnverifiedSuccess()
    {
        var update = AgentDocker.UpdatePayload(new(null, 64, null, null, null));
        using var payload = JsonDocument.Parse(update);
        Assert.False(payload.RootElement.TryGetProperty("MemorySwap", out _));
        byte[] inspect = System.Text.Encoding.UTF8.GetBytes($$"""
        {"Id":"{{Id}}","HostConfig":{"Memory":67108864,"MemorySwap":134217728} }
        """);
        var accepted = "{\"Warnings\":[]}"u8.ToArray();
        Assert.True(AgentDocker.Applied(Id, update, accepted, inspect));
        Assert.False(AgentDocker.Applied(Id, update, "{\"Warnings\":[\"unsupported\"]}"u8.ToArray(), inspect));
        Assert.False(AgentDocker.Applied(Id, AgentDocker.UpdatePayload(new(null, 128, null, null, null)), accepted, inspect));
        Assert.False(AgentDocker.Applied(Id, AgentDocker.UpdatePayload(new(null, 64, -1, null, null)), accepted, inspect));
        Assert.False(AgentDocker.Applied(new string('b', 64), update, accepted, inspect));
    }

    [Fact]
    public async Task ResourceRpcIsTargetedAndNeverReturnsAgentErrors()
    {
        var tunnel = new ResourceTunnel();
        var update = new ResourceLimits(0.75, null, null, null, null);
        async Task<int?> Status(string target, string id, ResourceLimits? change) =>
            (await ContainersEndpoints.RemoteResourcesAsync(target, id, change, tunnel, default) as IStatusCodeHttpResult)?.StatusCode;
        Assert.Equal(503, await Status("other", Id, update));
        Assert.Equal(400, await Status("node", "name", update));
        Assert.Equal(400, await Status("node", Id, update with { CpuCores = -1 }));
        Assert.Null(tunnel.Last);
        tunnel.Reply = new(false, "Unknown action: resources.update");
        Assert.Equal(501, await Status("node", Id, update));
        tunnel.Reply = new(false, "private token");
        var error = await ContainersEndpoints.RemoteResourcesAsync("node", Id, update, tunnel, default);
        var body = Assert.IsType<GenericApiResponse>(Assert.IsAssignableFrom<IValueHttpResult>(error).Value);
        Assert.DoesNotContain("private", body.Message);
        tunnel.Reply = new(true, "private", EnvContent: "private", Limits: new(2, 128, -1, "always", 0));
        Assert.Null(await ContainersEndpoints.RemoteResourcesAsync("node", Id, update, tunnel, default));
        Assert.Equal(new DockerRpcRequest("resources.update", ContainerId: Id, Limits: update), tunnel.Last);
        var wire = JsonSerializer.Serialize(tunnel.Last!, CorvusJsonSerializerContext.Default.DockerRpcRequest);
        var agent = JsonSerializer.Deserialize(wire, AgentModels.AgentJsonSerializerContext.Default.DockerRpcRequest);
        Assert.Equal(0.75, agent!.Limits!.CpuCores);
        var read = await ContainersEndpoints.RemoteResourcesAsync("node", Id, null, tunnel, default);
        var data = Assert.IsType<ContainerResourceUpdateRequest>(Assert.IsAssignableFrom<IValueHttpResult>(read).Value);
        Assert.Equal(128L, data.MemoryMb);
        Assert.Equal("resources.read", tunnel.Last!.Action);
    }

    private sealed class ResourceTunnel : ISystemTunnelManager
    {
        public DockerRpcRequest? Last;
        public DockerRpcResponse Reply = new(false);
        public bool IsConnected(string id) => id == "node";
        public Task<DockerRpcResponse> SendDockerRequestAsync(string id, DockerRpcRequest request, TimeSpan? timeout = null)
        {
            Assert.Equal("node", id);
            Last = request;
            return Task.FromResult(Reply);
        }
        public void RegisterTunnel(string id, WebSocket socket) => throw new NotSupportedException();
        public void UnregisterTunnel(string id, WebSocket socket) => throw new NotSupportedException();
        public WebSocket? GetActiveSocket(string id) => throw new NotSupportedException();
        public Task SendRawBinaryAsync(string id, ReadOnlyMemory<byte> binary) => throw new NotSupportedException();
        public void HandleRpcResponse(string id, WebSocket socket, string correlationId, DockerRpcResponse result) => throw new NotSupportedException();
    }

    private sealed class SocketStub : WebSocket
    {
        public int Sends;
        public WebSocketState Current = WebSocketState.Open;
        public override WebSocketState State => Current;
        public override WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override string? SubProtocol => null;
        public override void Abort() { }
        public override void Dispose() { }
        public override Task CloseAsync(WebSocketCloseStatus status, string? reason, CancellationToken ct) => Task.CompletedTask;
        public override Task CloseOutputAsync(WebSocketCloseStatus status, string? reason, CancellationToken ct) => Task.CompletedTask;
        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken ct) => throw new NotSupportedException();
        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType type, bool end, CancellationToken ct)
        {
            Sends++;
            return Task.CompletedTask;
        }
    }
}
