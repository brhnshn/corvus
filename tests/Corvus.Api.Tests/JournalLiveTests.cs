using System.Net.WebSockets;
using Corvus.Api.Endpoints;
using Corvus.Api.Models.Systems;
using Corvus.Api.Services.Systems;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Corvus.Api.Tests;

public sealed class JournalLiveTests
{
    private sealed class Tunnel(DockerRpcResponse response) : ISystemTunnelManager
    {
        public DockerRpcRequest? Last;
        public bool IsConnected(string id) => id == "node-b";
        public Task<DockerRpcResponse> SendDockerRequestAsync(string systemId, DockerRpcRequest request, TimeSpan? timeout = null)
        {
            Assert.Equal("node-b", systemId);
            Assert.Equal(TimeSpan.FromSeconds(6), timeout);
            Last = request;
            return Task.FromResult(response);
        }
        public void RegisterTunnel(string id, WebSocket socket) => throw new NotSupportedException();
        public void UnregisterTunnel(string id, WebSocket socket) => throw new NotSupportedException();
        public WebSocket? GetActiveSocket(string id) => throw new NotSupportedException();
        public Task SendRawBinaryAsync(string id, ReadOnlyMemory<byte> binary) => throw new NotSupportedException();
        public void HandleRpcResponse(string id, WebSocket socket, string correlationId, DockerRpcResponse result) => throw new NotSupportedException();
    }

    private static Task<IResult> Read(Tunnel tunnel, string id = "node-b", string unit = "lab.service", string? cursor = "s=one") =>
        SystemsEndpoints.ReadJournalAsync(id, unit, 9999, cursor, tunnel, new DefaultHttpContext(), CancellationToken.None);

    [Fact]
    public async Task SelectedNodePreservesDuplicateLinesAndCursor()
    {
        var tunnel = new Tunnel(new(true, Logs: ["eşit", "eşit"], JournalCursor: "s=two;i=2"));
        var response = await Read(tunnel);
        var page = Assert.IsType<SystemdLogsDto>(Assert.IsAssignableFrom<IValueHttpResult>(response).Value);
        Assert.Equal(new[] { "eşit", "eşit" }, page.Logs);
        Assert.Equal("s=two;i=2", page.Cursor);
        Assert.Equal(new DockerRpcRequest("systemd.journal", ProjectName: "lab.service", TailLines: 500,
            JournalCursor: "s=one"), tunnel.Last);
    }

    [Theory]
    [InlineData("unknown", "lab.service", null, 503)]
    [InlineData("node-b", "../lab.service", null, 400)]
    [InlineData("node-b", "lab.service", "--follow", 400)]
    [InlineData("node-b", "lab.service", "s=x\n", 400)]
    public async Task RejectBeforeDispatch(string id, string unit, string? cursor, int status)
    {
        var tunnel = new Tunnel(new(false));
        var response = await Read(tunnel, id, unit, cursor);
        Assert.Equal(status, Assert.IsAssignableFrom<IStatusCodeHttpResult>(response).StatusCode);
        Assert.Null(tunnel.Last);
    }

    [Fact]
    public async Task OldAgentAndMalformedResultsAreNotEmptySuccesses()
    {
        foreach (var (response, status) in new (DockerRpcResponse, int)[]
        {
            (new(false, "Unknown systemd action: systemd.journal"), 501),
            (new(false, "Systemd operation failed: Journal cursor unavailable."), 410),
            (new(true, Logs: ["same"], JournalCursor: "s=one"), 502),
            (new(true, Logs: [], JournalCursor: "s=two"), 502),
            (new(true, Logs: [new string('x', 131073)], JournalCursor: "s=two"), 502)
        })
            Assert.Equal(status, Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Read(new Tunnel(response))).StatusCode);
    }
}
