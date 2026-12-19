extern alias Hub;
using System.Net;
using System.Text.Json;
using Corvus.Api.Endpoints;
using Corvus.Api.Models;
using Corvus.Api.Models.Systems;
using Command = Hub::Corvus.Shared.DockerAssetCommand;

namespace Corvus.Api.Tests;

public sealed class DockerAssetCommandTests
{
    private static readonly string Id = new('a', 64);

    [Fact]
    public void RestrictsOperationsAndRequiresExactConfirmation()
    {
        Assert.True(new Command("images", "pull", "library/alpine:latest").Valid());
        foreach (var reference in new[] { "alpine", "../path:v1", "hub:1234/a:v1", "private.host/r:t", "app:v&force=1", "app:v\n" })
            Assert.False(new Command("images", "pull", reference).Valid());
        Assert.False(new Command("images", "delete", Id, Id).Valid());
        Assert.False(new Command("volumes", "delete", "data", "data").Valid());
        Assert.False(new Command("volumes", "delete", "data", "DATA", true).Valid());
        Assert.False(new Command("networks", "create", "bridge").Valid());
        Assert.False(new Command("networks", "connect", Id, Container: "short").Valid());
        Assert.True(new Command("networks", "disconnect", Id, Container: Id).Valid());
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(
            """{"kind":"volumes","operation":"delete","target":"data","force":true}""",
            CorvusJsonSerializerContext.Default.DockerAssetCommand));
    }

    [Fact]
    public async Task AgentRequiresAuthenticatedAdminAndSharesWireContract()
    {
        var req = new DockerRpcRequest("assets.change", AssetCommand: new Command("volumes", "create", "test"));
        var bytes = JsonSerializer.SerializeToUtf8Bytes(req, CorvusJsonSerializerContext.Default.DockerRpcRequest);
        var parsed = JsonSerializer.Deserialize(bytes, Corvus.Agent.Models.AgentJsonSerializerContext.Default.DockerRpcRequest)!;
        Assert.Equal("test", parsed.AssetCommand!.Target);
        var agent = new Corvus.Agent.Services.AgentDockerClient("/nonexistent.sock");
        Assert.Equal("403", (await agent.ExecuteRpcActionAsync(parsed)).Message);
        var old = new AgentCapabilities(true, false, false, false, false);
        Assert.DoesNotContain("docker.assets", TargetCapabilities.Online("node", old, true).Actions);
        var capable = old with { AssetManagement = true };
        var readOnly = TargetCapabilities.Online("node", capable with { DockerReadOnly = true }, true);
        Assert.Equal(["docker.read"], readOnly.Actions);
        Assert.True(Corvus.Agent.Services.AgentDockerClient.RequiresDockerWrite("restart"));
        Assert.False(Corvus.Agent.Services.AgentDockerClient.RequiresDockerWrite("stats"));
        Assert.DoesNotContain("docker.assets", TargetCapabilities.Online("node", capable, true, true).Actions);
        Assert.Contains("docker.assets", TargetCapabilities.Online("node", capable, true).Actions);
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }

    [Fact]
    public async Task VolumeConflictNeverRetriesWithForce()
    {
        int calls = 0;
        using var http = new HttpClient(new Handler(req =>
        {
            if (++calls == 1)
            {
                Assert.Equal("/volumes", req.RequestUri!.PathAndQuery);
                return new(HttpStatusCode.OK) { Content = new StringContent("""{"Volumes":[{"Name":"db","Driver":"local"}]}""") };
            }
            Assert.Equal(HttpMethod.Delete, req.Method);
            Assert.Equal("/volumes/db", req.RequestUri!.PathAndQuery);
            return new(HttpStatusCode.Conflict);
        })) { BaseAddress = new("http://localhost") };
        Assert.Equal(409, await new Command("volumes", "delete", "db", "db", true).RunAsync(http, default));
        Assert.Equal(2, calls);
    }

    [Theory]
    [InlineData("{\"status\":\"Pulling\"}", 502)]
    [InlineData("{\"status\":\"Status: Downloaded newer image for alpine:latest\",\"id\":\"layer\"}", 502)]
    [InlineData("{\"status\":\"Status: Downloaded newer image for alpine:latest\"}", 204)]
    [InlineData("{\"status\":\"Status: Image is up to date for alpine:latest\"}", 204)]
    [InlineData("{\"status\":\"Status: Image is up to date for docker.io/library/alpine:latest\"}", 204)]
    [InlineData("{\"status\":\"Status: Downloaded newer image for \"}", 502)]
    [InlineData("{\"status\":\"Status: Downloaded newer image for alpine:3\"}", 502)]
    [InlineData("{\"status\":\"Status: Image is up to date for other/alpine:latest\"}", 502)]
    public async Task RequiresFinalPullStatus(string line, int code)
    {
        using var http = new HttpClient(new Handler(_ =>
            new(HttpStatusCode.OK) { Content = new StringContent(line) })) { BaseAddress = new("http://localhost") };
        Assert.Equal(code, await new Command("images", "pull", "alpine:latest").RunAsync(http, default));
    }

    [Fact]
    public async Task PullDetectsErrorInsideSuccessStream()
    {
        using var http = new HttpClient(new Handler(req =>
        {
            Assert.Equal("/images/create?fromImage=docker.io/alpine&tag=latest", req.RequestUri!.PathAndQuery);
            return new(HttpStatusCode.OK) { Content = new StringContent("{\"status\":\"pulling\"}\n{\"error\":\"private\"}\n") };
        })) { BaseAddress = new("http://localhost") };
        Assert.Equal(502, await new Command("images", "pull", "alpine:latest").RunAsync(http, default));
    }
}
