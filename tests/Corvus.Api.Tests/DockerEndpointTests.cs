using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Corvus.Api.Services.Docker;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Corvus.Api.Tests;

[CollectionDefinition("Docker environment", DisableParallelization = true)]
public class DockerEnvironmentCollection { }

[Collection("Docker environment")]
public class DockerEndpointTests
{
    [Theory]
    [InlineData("tcp://proxy:2375", "/socket", "tcp://proxy:2375")]
    [InlineData("", "/socket", "/socket")]
    [InlineData("   ", "/socket", "/socket")]
    [InlineData(" ", " ", "/configured")]
    [InlineData(null, "", "/configured")]
    [InlineData("unix://", "/socket", "unix://")]
    public void ConfiguredValue_UsesFirstNonBlankTarget(string? host, string socket, string expected)
    {
        var previousHost = Environment.GetEnvironmentVariable("DOCKER_HOST");
        var previousSocket = Environment.GetEnvironmentVariable("DOCKER_SOCKET");
        try
        {
            Environment.SetEnvironmentVariable("DOCKER_HOST", host);
            Environment.SetEnvironmentVariable("DOCKER_SOCKET", socket);
            var config = new ConfigurationBuilder().AddInMemoryCollection().Build();
            config["Docker:SocketPath"] = "/configured";
            Assert.Equal(expected, DockerEndpoint.ConfiguredValue(config));
        }
        finally
        {
            Environment.SetEnvironmentVariable("DOCKER_HOST", previousHost);
            Environment.SetEnvironmentVariable("DOCKER_SOCKET", previousSocket);
        }
    }

    [Fact]
    public void Resolve_UnixSocket_RequiresUnixPlatform()
    {
        const string host = "unix:///custom.sock";
        if (OperatingSystem.IsWindows())
            Assert.Throws<NotSupportedException>(() => DockerEndpoint.Resolve(host));
        else
            Assert.Equal("/custom.sock", DockerEndpoint.Resolve(host)?.UnixSocketPath);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Parse_Empty_ReturnsNull(string? value)
    {
        Assert.Null(DockerEndpoint.Parse(value));
    }

    [Theory]
    [InlineData("unix:///var/run/docker.sock", "/var/run/docker.sock")]
    [InlineData("/var/run/docker.sock", "/var/run/docker.sock")]
    [InlineData("/custom/path.sock", "/custom/path.sock")]
    public void Parse_UnixForms_ReturnsSocketPath(string value, string expected)
    {
        var ep = DockerEndpoint.Parse(value);
        Assert.NotNull(ep);
        Assert.False(ep!.IsTcp);
        Assert.Equal(expected, ep.UnixSocketPath);
    }

    [Theory]
    [InlineData("tcp://socket-proxy:2375", "socket-proxy", 2375)]
    [InlineData("tcp://10.0.0.5:4243", "10.0.0.5", 4243)]
    [InlineData("tcp://dockerhost", "dockerhost", 2375)]
    public void Parse_Tcp_ReturnsHostAndPort(string value, string host, int port)
    {
        var ep = DockerEndpoint.Parse(value);
        Assert.NotNull(ep);
        Assert.True(ep!.IsTcp);
        Assert.Equal(host, ep.TcpHost);
        Assert.Equal(port, ep.TcpPort);
    }

    [Theory]
    [InlineData("https://host:2376")]
    [InlineData("ssh://user@host")]
    [InlineData("npipe:////remote/pipe/docker_engine")]
    [InlineData("npipe:////./pipe/../other")]
    [InlineData("npipe:////./pipe/")]
    [InlineData("tcp://")]
    [InlineData("unix://")]
    [InlineData("unix://   ")]
    public void Parse_UnsupportedOrInvalid_Throws(string value)
    {
        Assert.Throws<NotSupportedException>(() => DockerEndpoint.Parse(value));
    }

    [Fact]
    public async Task Transport_UsesOnlyTheConfiguredLocalPipeOnWindows()
    {
        var name = "corvus-" + Guid.NewGuid().ToString("N");
        var host = "npipe:////./pipe/" + name;
        var previous = Environment.GetEnvironmentVariable("DOCKER_HOST");
        try
        {
            Environment.SetEnvironmentVariable("DOCKER_HOST", host);
            using var transport = new DockerHttpTransport(new ConfigurationBuilder().Build());
            if (!OperatingSystem.IsWindows())
            {
                await Assert.ThrowsAsync<NotSupportedException>(() => transport.CreateRawDockerStreamAsync());
                return;
            }

            using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var connected = server.WaitForConnectionAsync(timeout.Token);
            using var stream = await transport.CreateRawDockerStreamAsync(timeout.Token);
            await connected;
            var start = new System.Diagnostics.ProcessStartInfo("docker");
            start.Environment["DOCKER_HOST"] = "unix:///tmp/other.sock";
            Services.ComposeFileService.ConfigureDockerTarget(start, host);
            Assert.Equal(host, start.Environment["DOCKER_HOST"]);
        }
        finally
        {
            Environment.SetEnvironmentVariable("DOCKER_HOST", previous);
        }
    }

    [Fact]
    public async Task Transport_TcpEndpoint_SpeaksPlainHttp()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            using var stream = client.GetStream();
            var buf = new byte[4096];
            int read = await stream.ReadAsync(buf);
            string request = Encoding.ASCII.GetString(buf, 0, read);
            var body = "OK";
            var resp = $"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(resp));
            return request;
        });

        var previousHost = Environment.GetEnvironmentVariable("DOCKER_HOST");
        Environment.SetEnvironmentVariable("DOCKER_HOST", $"tcp://127.0.0.1:{port}");
        try
        {
            using var transport = new DockerHttpTransport(new ConfigurationBuilder().Build());
            var response = await transport.HttpClient.GetAsync("/_ping");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("OK", await response.Content.ReadAsStringAsync());
            Assert.StartsWith("GET /_ping", await server);
        }
        finally
        {
            Environment.SetEnvironmentVariable("DOCKER_HOST", previousHost);
            listener.Stop();
        }
    }
}
