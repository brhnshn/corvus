using System.Net;
using Corvus.Agent.Services;
using Corvus.Api.Utils;
using Xunit;

namespace Corvus.Api.Tests;

// Dockerfile HEALTHCHECK kabuk/curl olmadan ikili dosyanın kendisini `--healthcheck` ile çağırır
public class ContainerHealthcheckTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public Uri? LastUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUri = request.RequestUri;
            return Task.FromResult(respond(request));
        }
    }

    [Theory]
    [InlineData(new[] { "--healthcheck" }, true)]
    [InlineData(new string[0], false)]
    [InlineData(new[] { "--hub-url", "--healthcheck" }, false)]
    [InlineData(new[] { "--HEALTHCHECK" }, false)]
    public void Healthcheck_flag_is_detected_only_as_first_argument(string[] args, bool expected)
    {
        Assert.Equal(expected, HealthProbe.IsRequested(args));
        Assert.Equal(expected, AgentHealth.IsRequested(args));
    }

    [Fact]
    public async Task Api_probe_returns_zero_on_success_and_targets_loopback_auth_status()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));

        int code = await HealthProbe.RunAsync("8090", handler);

        Assert.Equal(0, code);
        Assert.Equal("http://127.0.0.1:8090/api/auth/status", handler.LastUri?.ToString());
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task Api_probe_returns_one_on_error_status(HttpStatusCode status)
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(status));

        Assert.Equal(1, await HealthProbe.RunAsync("8090", handler));
    }

    [Fact]
    public async Task Api_probe_returns_one_when_server_is_unreachable()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("connection refused"));

        Assert.Equal(1, await HealthProbe.RunAsync("8090", handler));
    }

    [Fact]
    public async Task Api_probe_returns_one_on_invalid_port()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));

        Assert.Equal(1, await HealthProbe.RunAsync("not-a-port", handler));
    }

    [Fact]
    public void Agent_check_fails_without_heartbeat()
    {
        string path = Path.Combine(Path.GetTempPath(), $"corvus-hb-{Guid.NewGuid():N}");

        Assert.Equal(1, AgentHealth.Check(path));
    }

    [Fact]
    public void Agent_check_passes_on_fresh_heartbeat_and_fails_when_stale()
    {
        string path = Path.Combine(Path.GetTempPath(), $"corvus-hb-{Guid.NewGuid():N}");
        try
        {
            AgentHealth.MarkAlive(path);
            DateTime written = File.GetLastWriteTimeUtc(path);

            Assert.Equal(0, AgentHealth.Check(path, written.AddSeconds(5)));
            Assert.Equal(1, AgentHealth.Check(path, written + AgentHealth.MaxAge + TimeSpan.FromSeconds(1)));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
