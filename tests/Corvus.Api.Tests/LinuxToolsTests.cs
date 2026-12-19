using System.Text.Json;
using Corvus.Api.Endpoints;
using Corvus.Api.Models;
using Corvus.Api.Models.Systems;
using Microsoft.AspNetCore.Http;
using AgentModel = Corvus.Agent.Models;

namespace Corvus.Api.Tests;

public sealed class LinuxToolsTests
{
    [Theory]
    [InlineData("")]
    [InlineData("35 (worker) S 1")]
    [InlineData("35 (worker)")]
    public void RejectsTruncatedProcessRows(string row)
        => Assert.Throws<FormatException>(() => LinuxTools.ParseStat(row));

    [Fact]
    public void ParsesNestedNamesAndKernelFields()
    {
        string[] fields = Enumerable.Range(3, 22).Select(i => i.ToString()).ToArray();
        var p = LinuxTools.ParseStat("35 (build (test) 2) " + string.Join(" ", fields));
        Assert.Equal("build (test) 2", p.Name);
        Assert.Equal(4, p.Parent);
        Assert.Equal(29, p.Ticks);
        Assert.Equal(22, p.Start);
        Assert.Equal(24, p.Pages);
    }

    [Fact]
    public void CronDoesNotExposeArgumentsOrEnvironment()
    {
        Assert.Null(LinuxTools.Cron("TOKEN=private", "a"));
        Assert.Null(LinuxTools.Cron("# * * * * root secret", "a"));
        Assert.Equal(new HostJob("a", "*/5 * * * 1-5", "app", false, false),
            LinuxTools.Cron("*/5 * * * 1-5 app secret --key=private", "a"));
        Assert.Equal(new HostJob("b", "@daily", "root", false, false), LinuxTools.Cron("@daily root secret", "b"));
    }

    [Fact]
    public void StoragePreservesSpacesAndReportsTruncation()
    {
        var data = LinuxTools.Storage("header\n/dev/sda1 ext4 40 30 8 79% /with space\nbad\n");
        Assert.True(data.Partial);
        Assert.Equal(new HostDisk("/dev/sda1", "ext4", "/with space", 40, 30, 8), Assert.Single(data.Disks));
        Assert.False(data.Valid("jobs"));
    }

    [Fact]
    public void RequiresExactConfirmationAndSafeTarget()
    {
        string stamp = Guid.NewGuid() + "-345";
        Assert.True(new HostControl("TERM", "42", stamp, "TERM 42").Valid());
        Assert.False(new HostControl("TERM", "1", stamp, "TERM 1").Valid());
        Assert.False(new HostControl("TERM", "42", null, "TERM 42").Valid());
        Assert.False(new HostControl("TERM", "42", stamp, "TERM 41").Valid());
        Assert.False(new HostControl("start", "-a.timer", null, "start -a.timer").Valid());
        Assert.False(new HostControl("stop", "../a.timer", null, "stop ../a.timer").Valid());
        Assert.True(new HostControl("stop", "backup.timer", null, "stop backup.timer").Valid());
    }

    [Fact]
    public async Task RequiresSelectedTargetAndAdminBeforeDispatch()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["X-System-Id"] = "other";
        Task<IResult> Read() => SystemsEndpoints.ReadLinuxTools("node", "jobs", context, null!, default);
        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Read()).StatusCode);
        context.Request.Headers["X-System-Id"] = "node";
        Assert.Equal(403, Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Read()).StatusCode);
        context.Request.QueryString = new QueryString("?systemId=other");
        Assert.False(SystemsEndpoints.MatchesLinuxTarget("node", context));
        Assert.False((await LinuxTools.ExecuteAsync(new("host.jobs"), default)).Success);
    }

    [Fact]
    public void GeneratedRpcContractsRoundTrip()
    {
        var req = new DockerRpcRequest("host.control", HasAdminSession: true, Control: new("stop", "a.timer", null, "stop a.timer"));
        var hub = CorvusJsonSerializerContext.Default;
        var agent = AgentModel.AgentJsonSerializerContext.Default;
        var parsed = JsonSerializer.Deserialize(JsonSerializer.Serialize(req, hub.DockerRpcRequest), agent.DockerRpcRequest)!;
        Assert.True(parsed.HasAdminSession);
        Assert.Equal("a.timer", parsed.Control!.Target);
        var response = new AgentModel.DockerRpcResponse(true, Inventory: new([], [], [new("a.timer", "active", "systemd", true, true)], false));
        var result = JsonSerializer.Deserialize(JsonSerializer.Serialize(response, agent.DockerRpcResponse), hub.DockerRpcResponse)!;
        Assert.True(result.Inventory!.Valid("jobs"));
        Assert.True(Assert.Single(result.Inventory.Jobs).Manage);
    }
}
