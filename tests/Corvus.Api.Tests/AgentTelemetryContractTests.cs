using System.Text.Json;
using Corvus.Api.Models;
using Corvus.Api.Models.Systems;
using Corvus.Api.Endpoints;
using Corvus.Api.Services.Systems;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Corvus.Api.Tests;

public class AgentTelemetryContractTests
{
    [Theory]
    [InlineData(null, "unix:///var/run/docker.sock")]
    [InlineData("/tmp/lab.sock", "unix:///tmp/lab.sock")]
    public void ComposeUsesAgentSocketDespiteInheritedContext(string? path, string expectedHost)
    {
        var client = path is null ? new Corvus.Agent.Services.AgentDockerClient()
            : new Corvus.Agent.Services.AgentDockerClient(path);
        var psi = new System.Diagnostics.ProcessStartInfo();
        psi.Environment["DOCKER_CONTEXT"] = "other";
        psi.Environment["DOCKER_HOST"] = "unix:///other.sock";
        client.ConfigureComposeEndpoint(psi);
        Assert.False(psi.Environment.ContainsKey("DOCKER_CONTEXT"));
        Assert.Equal(expectedHost, psi.Environment["DOCKER_HOST"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LiveInventorySerializesFromRingBuffer(bool populated)
    {
        var buffer = new TelemetryRingBuffer();
        buffer.Push("lab", default, populated ? [new SystemContainerCacheEntity { ContainerId = "lab-app" }] : []);
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        using var body = new MemoryStream();
        context.Response.Body = body;
        await SystemsEndpoints.InventoryResult(buffer.GetInventory("lab")!).ExecuteAsync(context);
        using var doc = JsonDocument.Parse(body.ToArray());
        Assert.Equal(populated ? 1 : 0, doc.RootElement.GetArrayLength());
        if (populated) Assert.Equal("lab-app", doc.RootElement[0].GetProperty("containerId").GetString());
    }

    [Fact]
    public void SystemDetailExposesTelemetryMeasurementsWithoutBufferPadding()
    {
        var point = new SystemTelemetryPoint(123, 4.5f, 2, 10, 20, 30, 40, 50, 60, 1, 2, 3);
        var detail = new SystemDetailDto(new SystemEntity(), [], point, [], 0, 0);
        var json = JsonSerializer.SerializeToElement(detail, CorvusJsonSerializerContext.Default.SystemDetailDto);
        var latest = json.GetProperty("latestPoint");

        Assert.Equal(12, latest.EnumerateObject().Count());
        Assert.Equal(123L, latest.GetProperty("timestampUnixSeconds").GetInt64());
        Assert.Equal(4.5f, latest.GetProperty("cpuPercent").GetSingle());
        Assert.Equal(2, latest.GetProperty("cpuCores").GetInt32());
        Assert.Equal(10L, latest.GetProperty("ramUsedBytes").GetInt64());
        Assert.Equal(20L, latest.GetProperty("ramTotalBytes").GetInt64());
        Assert.Equal(30L, latest.GetProperty("diskUsedBytes").GetInt64());
        Assert.Equal(40L, latest.GetProperty("diskTotalBytes").GetInt64());
        Assert.Equal(50L, latest.GetProperty("netRxBytesSec").GetInt64());
        Assert.Equal(60L, latest.GetProperty("netTxBytesSec").GetInt64());
        Assert.Equal(1f, latest.GetProperty("loadAvg1m").GetSingle());
        Assert.Equal(2f, latest.GetProperty("loadAvg5m").GetSingle());
        Assert.Equal(3f, latest.GetProperty("loadAvg15m").GetSingle());
    }
}
