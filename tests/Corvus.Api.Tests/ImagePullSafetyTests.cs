using System.Net;
using Corvus.Api.Services;
using Corvus.Api.Services.Docker;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Corvus.Api.Tests;

public class ImagePullSafetyTests
{
    private sealed class Handler(string content) : HttpMessageHandler
    {
        public int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests++;
            var response = new HttpResponseMessage(HttpStatusCode.OK) {Content = new StringContent(content)};
            response.Headers.TryAddWithoutValidation("Docker-Content-Digest", "sha256:8888888888888888888888888888888888888888888888888888888888888888");
            return Task.FromResult(response);
        }
    }

    private sealed class Transport(Handler handler) : IDockerHttpTransport
    {
        public HttpClient HttpClient { get; } = new(handler){BaseAddress = new Uri("http://docker.invalid")};
        public Task<Stream> CreateRawDockerStreamAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void Dispose() => HttpClient.Dispose();
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("{}", false)]
    [InlineData("invalid", false)]
    [InlineData("{\"status\":\"Pull complete\",\"id\":\"layer\"}", false)]
    [InlineData("{\"status\":\"Status: Downloaded newer image for nginx:latest\"}\n{\"errorDetail\":{}}", false)]
    [InlineData("{\"status\":\"Downloading\"}\n{\"status\":\"Status: Downloaded newer image for nginx:latest\"}", true)]
    [InlineData("{\"status\":\"Status: Image is up to date for nginx:latest\"}", true)]
    public async Task RequiresTerminalRecord(string data, bool success)
    {
        using var transport = new Transport(new Handler(data));
        var client = new DockerImageClient(transport, NullLogger<DockerHttpClient>.Instance);
        Assert.Equal(success, await client.PullImageAsync("nginx:latest"));
    }

    [Theory]
    [InlineData("nginx@sha256:9999999999999999999999999999999999999999999999999999999999999999")]
    [InlineData("nginx:1@sha256:9999999999999999999999999999999999999999999999999999999999999999")]
    [InlineData("nginx:latest")]
    public async Task NoAutomaticUpdateForPinnedOrUncomparableImage(string name)
    {
        var handler = new Handler("");
        using var http = new HttpClient(handler);
        var registry = new OciRegistryClient(http, NullLogger<OciRegistryClient>.Instance);
        var result = await registry.CheckContainerUpdateAsync("c", name,"sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",["other@sha256:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"]);
        Assert.False(result.HasUpdate);
        Assert.Equal(0, handler.Requests);
        if (!name.Contains('@')) Assert.NotNull(result.Error);
    }

    [Fact]
    public async Task MatchesCanonicalRepository()
    {
        using var http = new HttpClient(new Handler(""));
        var registry = new OciRegistryClient(http, NullLogger<OciRegistryClient>.Instance);
        var result = await registry.CheckContainerUpdateAsync("c", "nginx:latest",null,
            ["mirror.example/nginx@sha256:cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc", "docker.io/library/nginx@sha256:8888888888888888888888888888888888888888888888888888888888888888"]);
        Assert.Equal("sha256:8888888888888888888888888888888888888888888888888888888888888888",result.LocalDigest);
        Assert.False(result.HasUpdate);
    }

    [Fact]
    public async Task OversizedRecordFailsEvenWithTerminalStatus()
    {
        var data = "{\"status\":\"Status: Downloaded newer image for " + new string('x', 65536) + "\"}";
        using var transport = new Transport(new Handler(data));
        var client = new DockerImageClient(transport, NullLogger<DockerHttpClient>.Instance);
        Assert.False(await client.PullImageAsync("nginx:latest"));
    }

    [Fact]
    public async Task CompleteRecordCanCrossBufferBoundary()
    {
        var data = "{\"status\":\"" + new string('x', 8192) + "\"}\r\n{\"status\":\"Status: Image is up to date for busybox\"}\n";
        using var transport = new Transport(new Handler(data));
        var client = new DockerImageClient(transport, NullLogger<DockerHttpClient>.Instance);
        Assert.True(await client.PullImageAsync("busybox"));
    }
}
