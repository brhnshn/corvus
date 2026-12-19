using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Corvus.Agent.Models;
using Corvus.Agent.Services;
using Corvus.Api.Endpoints;
using Corvus.Api.Services.Systems;
using Xunit;

namespace Corvus.Api.Tests;

public class OperationsTransportTests
{
    [Theory]
    [InlineData("204 No Content", "delete", true)]
    [InlineData("304 Not Modified", "stop", true)]
    [InlineData("404 Not Found", "restart", false)]
    [InlineData("409 Conflict", "delete", false)]
    [InlineData("500 Error", "start", false)]
    [InlineData("500 Error", "logs", false)]
    [InlineData("broken", "stop", false)]
    public async Task DockerResponseChecked(string status, string action, bool success)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        string path = Path.Combine(Path.GetTempPath(), "c-" + Guid.NewGuid().ToString("N")[..10]);
        using var server = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            server.Bind(new UnixDomainSocketEndPoint(path));
            server.Listen(1);
            var task = new AgentDockerClient(path).ExecuteRpcActionAsync(new(action, "demo"), timeout.Token);
            using var client = await server.AcceptAsync(timeout.Token);
            using var stream = new NetworkStream(client);
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            while (!string.IsNullOrEmpty(await reader.ReadLineAsync(timeout.Token))) { }
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), timeout.Token);
            client.Shutdown(SocketShutdown.Send);
            Assert.Equal(success, (await task).Success);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void RemoteStatsUseDockerDeltas()
    {
        var stats = AgentDockerClient.ParseStats("a", Encoding.UTF8.GetBytes("""
            {"cpu_stats":{"cpu_usage":{"total_usage":200},"system_cpu_usage":1000,"online_cpus":2},
             "precpu_stats":{"cpu_usage":{"total_usage":150},"system_cpu_usage":800},
             "memory_stats":{"usage":40,"limit":100},
             "networks":{"eth0":{"rx_bytes":12,"tx_bytes":24}}}
            """));
        Assert.Equal(50, stats.CpuPercent);
        Assert.Equal(40, stats.MemoryPercent);
        Assert.Equal(12, stats.NetworkRxBytes);
        Assert.Equal(24, stats.NetworkTxBytes);
    }

    [Fact]
    public async Task ExpiredCommandDoesNotTouchDocker()
    {
        var result = await new AgentDockerClient("missing").ExecuteRpcActionAsync(new("restart", "demo", ExpiresAtUnixMs: 1));
        Assert.False(result.Success);
        Assert.Contains("expired", result.Message);
    }

    [Fact]
    public void TelemetryChunkingCommitsOnlyCompleteSnapshots()
    {
        var payload = new AgentTelemetryPayload(1, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10,
            [new SystemContainerCacheEntity { ContainerId = "entry", Name = new string('n', 1150000) }]);
        var frames = AgentTunnelClient.SerializeTelemetry(payload).ToList();
        Assert.True(frames.Count > 1);
        Assert.All(frames, frame => Assert.InRange(frame.Length, 1, 1024 * 1024));
        var assembly = new TelemetryAssembly();
        Assert.Throws<JsonException>(() => assembly.Read(frames[^1]));
        foreach (var frame in frames.SkipLast(1)) Assert.Null(assembly.Read(frame));
        var container = Assert.Single(assembly.Read(frames[^1])!.Telemetry!.Containers!);
        Assert.Equal("entry", container.ContainerId);
        Assert.Null(container.CpuPercent);
        Assert.Null(container.MemoryBytes);
    }

    [Fact]
    public void EmptyInventoryIsAuthoritativeAndMissingIsNot()
    {
        var ring = new TelemetryRingBuffer();
        Assert.Null(ring.GetInventory("a"));
        ring.UpdateContainers("a", [new() { ContainerId = "c" }]);
        ring.Push("a", default, null);
        Assert.Single(ring.GetInventory("a")!);
        ring.Push("a", default, []);
        Assert.Empty(ring.GetInventory("a")!);
    }

    [Fact]
    public void SystemdOutputUsesNativeUnitKeys()
    {
        var row = Assert.Single(SystemdServiceClient.ParseUnits("""
            [{"unit":"demo.service","load":"loaded","active":"active","sub":"running"}]
            """));
        Assert.Equal("demo.service", row.Name);
        Assert.Equal("loaded", row.LoadState);
        Assert.Equal("active", row.ActiveState);
        Assert.Equal("running", row.SubState);
        Assert.Throws<JsonException>(() => SystemdServiceClient.ParseUnits("[{}]"));
    }

    [Fact]
    public async Task EverySplitOfResizeIsConsumedExactlyOnce()
    {
        using var input = new TerminalInput();
        using var stream = new MemoryStream();
        var frame = Encoding.UTF8.GetBytes("""{"type":"resize","cols":81,"rows":24}""");
        int calls = 0;
        Task<bool> Resize(int cols, int rows)
        {
            Assert.Equal((81, 24), (cols, rows));
            calls++;
            return Task.FromResult(true);
        }
        for (int split = 0; split <= frame.Length; split++)
        {
            await input.PushAsync(frame.AsMemory(0, split), WebSocketMessageType.Text, false, stream, Resize, default);
            Assert.Equal(split, calls);
            await input.PushAsync(frame.AsMemory(split), WebSocketMessageType.Text, true, stream, Resize, default);
            Assert.Equal(split + 1, calls);
            Assert.Equal(0, stream.Length);
        }
        await input.PushAsync("hello"u8.ToArray(), WebSocketMessageType.Text, true, stream, Resize, default);
        Assert.Equal("hello", Encoding.UTF8.GetString(stream.ToArray()));
    }
}
