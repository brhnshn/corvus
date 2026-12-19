using System.Net.WebSockets;
using System.Text.Json;
using Corvus.Api.Data;
using Corvus.Api.Endpoints;
using Corvus.Api.Models;
using Corvus.Api.Models.Systems;
using Corvus.Api.Services;
using Corvus.Api.Services.Systems;
using Microsoft.Extensions.Logging.Abstractions;
using AgentModels = Corvus.Agent.Models;

namespace Corvus.Api.Tests;

public sealed class TargetCapabilitiesTests
{
    private static readonly AgentCapabilities Full = new(true, true, true, true, true);

    private sealed class Clock : TimeProvider
    {
        public long Seconds;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Seconds;
    }

    [Fact]
    public async Task ToolProbeRetriesAfterOneMinuteAndSharesInFlightWork()
    {
        var clock = new Clock();
        var next = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        var tools = new HostTools((_, _) => ++calls == 1 ? Task.FromResult(false) : next.Task, true, clock);
        Assert.False(await tools.Journal);
        clock.Seconds = 59;
        Assert.False(await tools.Journal);
        clock.Seconds = 60;
        var refresh = tools.Journal;
        clock.Seconds = 121;
        Assert.Same(refresh, tools.Journal);
        next.SetResult(true);
        Assert.True(await refresh);
        Assert.Equal(2, calls);
    }

    [Theory]
    [InlineData("[]", true)]
    [InlineData("[{\"Id\":\"abc\"}]", true)]
    [InlineData("[{}]", false)]
    [InlineData("{\"message\":\"permission denied\"}", false)]
    public void RequiresInventoryInsteadOfPing(string body, bool valid)
    {
        Assert.Equal("/containers/json?all=1&limit=1", HostTools.InventoryProbe);
        Assert.Equal(valid, HostTools.IsInventory(System.Text.Encoding.UTF8.GetBytes(body)));
    }

    [Theory]
    [InlineData(null, null, false)]
    [InlineData("TRUE", "/var/run/docker.sock", true)]
    [InlineData("1", "tcp://gateway:2375", true)]
    [InlineData(null, "tcp://docker-read:2375", true)]
    [InlineData(null, "tcp://gateway:2375", false)]
    [InlineData(null, "https://gateway:2376", true)]
    public void MonitoringProfileHidesDockerMutations(string? flag, string? endpoint, bool readOnly)
    {
        bool detected = SystemsEndpoints.IsReadOnlyDocker(flag, endpoint);
        Assert.Equal(readOnly, detected);
        var view = TargetCapabilities.Online("local-host", Full, true, detected);
        Assert.Contains("docker.read", view.Actions);
        Assert.Contains("systemd.manage", view.Actions);
        Assert.Equal(!readOnly, view.Compose);
        foreach (var action in new[] { "docker.manage", "compose.files", "compose.manage" })
            Assert.Equal(!readOnly, view.Actions.Contains(action));
    }

    [Fact]
    public async Task LocalCliAndJournalAreIndependentOfSystemd()
    {
        var tools = new HostTools((name, _) => Task.FromResult(name is "journalctl" or "docker-compose"), true);
        var view = await SystemsEndpoints.LocalCapabilitiesAsync("local-host", true, _ => Task.FromResult(true),
            tools, false, default);
        Assert.Equal("local-host", view.SystemId);
        Assert.True(view.Compose);
        Assert.False(view.Systemd);
        Assert.Contains("journal.read", view.Actions);
        Assert.Contains("compose.manage", view.Actions);

        var failed = await SystemsEndpoints.LocalCapabilitiesAsync("local", true,
            _ => throw new HttpRequestException("/private/docker.sock"), tools, false, default);
        Assert.Equal("online", failed.Status);
        Assert.Equal(new[] { "journal.read" }, failed.Actions);
    }

    [Fact]
    public void ViewerCannotDiscoverPrivilegedFeaturesAndAdminCanEditWithoutCli()
    {
        var viewer = TargetCapabilities.Online("node", Full, false);
        Assert.Equal(new[] { "docker.read", "systemd.read" }, viewer.Actions);
        Assert.False(viewer.Journal);
        Assert.False(viewer.Compose);
        var admin = TargetCapabilities.Online("node", Full with { Compose = false }, true);
        Assert.Contains("compose.files", admin.Actions);
        Assert.DoesNotContain("compose.manage", admin.Actions);
        Assert.DoesNotContain("compose.files", TargetCapabilities.Online("node",
            Full with { Docker = false }, true).Actions);
    }

    [Fact]
    public async Task AgentRespondsWithoutDockerAndSerializesOnlyCapabilityFlags()
    {
        var tools = new Corvus.Agent.Services.HostTools((name, _) => Task.FromResult(name == "systemctl"), true);
        var agent = new Corvus.Agent.Services.AgentDockerClient(Path.Combine(Path.GetTempPath(),
            "missing-" + Guid.NewGuid().ToString("N")), tools);
        var response = await agent.ExecuteRpcActionAsync(new AgentModels.DockerRpcRequest("systemd.capabilities"));
        var json = JsonSerializer.Serialize(response, AgentModels.AgentJsonSerializerContext.Default.DockerRpcResponse);
        var hub = JsonSerializer.Deserialize(json, CorvusJsonSerializerContext.Default.DockerRpcResponse);
        Assert.True(hub!.Success);
        Assert.Equal(new AgentCapabilities(false, false, true, false, false), hub.Capabilities);
        Assert.Null(hub.Message);
        Assert.DoesNotContain("missing-", json);
    }

    private sealed class Tunnel : ISystemTunnelManager
    {
        public bool Connected;
        public DockerRpcResponse Reply = new(false);
        public int Calls;
        public bool IsConnected(string id) => Connected;
        public Task<DockerRpcResponse> SendDockerRequestAsync(string id, DockerRpcRequest request, TimeSpan? timeout = null)
        {
            Calls++;
            Assert.Equal("node", id);
            Assert.Equal(new DockerRpcRequest("systemd.capabilities"), request);
            Assert.Equal(TimeSpan.FromSeconds(6), timeout);
            return Task.FromResult(Reply);
        }
        public void RegisterTunnel(string id, WebSocket socket) => throw new NotSupportedException();
        public void UnregisterTunnel(string id, WebSocket socket) => throw new NotSupportedException();
        public WebSocket? GetActiveSocket(string id) => throw new NotSupportedException();
        public Task SendRawBinaryAsync(string id, ReadOnlyMemory<byte> binary) => throw new NotSupportedException();
        public void HandleRpcResponse(string id, WebSocket socket, string correlationId, DockerRpcResponse result) => throw new NotSupportedException();
    }

    [Fact]
    public async Task RemoteChecksRegistrationAndConnectionAndNeverEchoesRpcPayload()
    {
        var dir = Directory.CreateTempSubdirectory("corvus-capabilities-");
        try
        {
            var db = new TemporaryDatabase(Path.Combine(dir.FullName, "test.db"));
            DatabaseMigrator.Migrate(db, NullLogger.Instance);
            var repo = new SystemRepository(db);
            await repo.CreateAsync(new SystemEntity { Id = "node", Name = "node", Status = "online",
                CreatedAt = "t", UpdatedAt = "t" });
            var tunnel = new Tunnel();
            Task<TargetCapabilities?> Read(string id) =>
                SystemsEndpoints.RemoteCapabilitiesAsync(id, true, repo, tunnel, default);
            Assert.Null(await Read("unknown"));
            Assert.Equal("offline", (await Read("node"))!.Status);
            Assert.Equal(0, tunnel.Calls);
            tunnel.Connected = true;
            foreach (var (reply, status) in new (DockerRpcResponse, string)[]
            {
                (new(false, "Unknown systemd action: systemd.capabilities"), "upgrade_required"),
                (new(false, "private error", Capabilities: Full), "unavailable"),
                (new(true, "private error"), "unavailable"),
                (new(true, "private path", Logs: ["private log"], EnvContent: "private env", Capabilities: Full), "online")
            })
            {
                tunnel.Reply = reply;
                var view = Assert.IsType<TargetCapabilities>(await Read("node"));
                Assert.Equal(status, view.Status);
                Assert.Equal("node", view.SystemId);
                Assert.Equal(status == "online", view.Actions.Length > 0);
                string json = JsonSerializer.Serialize(view, CorvusJsonSerializerContext.Default.TargetCapabilities);
                Assert.DoesNotContain("private", json);
                Assert.Contains("\"systemId\":\"node\"", json);
            }
        }
        finally { dir.Delete(true); }
    }
}
