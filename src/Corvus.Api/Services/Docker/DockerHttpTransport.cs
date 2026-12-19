using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.IO.Pipes;

namespace Corvus.Api.Services.Docker;

public interface IDockerHttpTransport : IDisposable
{
    HttpClient HttpClient { get; }
    Task<Stream> CreateRawDockerStreamAsync(CancellationToken cancellationToken = default);
}

/// <summary>DOCKER_HOST / DOCKER_SOCKET değerinin ayrıştırılmış hali (unix soket yolu veya düz TCP uç noktası).</summary>
public sealed record DockerEndpoint(string? UnixSocketPath, string? TcpHost, int TcpPort)
{
    // Dockerfile supplies a default DOCKER_SOCKET, so an explicit DOCKER_HOST wins.
    internal static string? ConfiguredValue(IConfiguration? configuration)
    {
        var host = Environment.GetEnvironmentVariable("DOCKER_HOST");
        if (!string.IsNullOrWhiteSpace(host)) return host.Trim();
        var socket = Environment.GetEnvironmentVariable("DOCKER_SOCKET");
        if (!string.IsNullOrWhiteSpace(socket)) return socket.Trim();
        var configured = configuration?["Docker:SocketPath"];
        return string.IsNullOrWhiteSpace(configured) ? null : configured.Trim();
    }

    internal const string PipePrefix = "npipe:////./pipe/";
    internal string? PipeName { get; init; }

    internal static DockerEndpoint? Resolve(string? value)
    {
        var endpoint = Parse(value);
        if (OperatingSystem.IsWindows() && endpoint?.UnixSocketPath != null)
            throw new NotSupportedException("Windows Docker için yerel npipe:// veya tcp:// gerekli.");
        if (!OperatingSystem.IsWindows() && endpoint?.PipeName != null)
            throw new NotSupportedException("Docker named pipe yalnızca Windows üzerinde desteklenir.");
        return endpoint;
    }

    public bool IsTcp => TcpHost is not null;

    /// <summary>
    /// "unix:///var/run/docker.sock", "/var/run/docker.sock" veya "tcp://host:port" biçimlerini ayrıştırır.
    /// TLS gerektiren (tcp+tls/https) ve desteklenmeyen şemalar için NotSupportedException fırlatır.
    /// Boş değer null döner (varsayılan soket/pipe kullanılır).
    /// </summary>
    public static DockerEndpoint? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim();

        if (v.StartsWith("unix://", StringComparison.OrdinalIgnoreCase))
        {
            var path = v["unix://".Length..];
            if (path.Length == 0)
                throw new NotSupportedException("Docker Unix soket yolu boş olamaz.");
            return new DockerEndpoint(path, null, 0);
        }

        if (v.StartsWith("npipe://", StringComparison.OrdinalIgnoreCase))
        {
            var name = v.StartsWith(PipePrefix, StringComparison.OrdinalIgnoreCase) ? v[PipePrefix.Length..] : "";
            if (name.Length == 0 || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')))
                throw new NotSupportedException("Geçersiz yerel Docker named pipe adresi.");
            return new DockerEndpoint(null, null, 0) { PipeName = name };
        }

        if (v.StartsWith("tcp://", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(v, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
            {
                throw new NotSupportedException($"Geçersiz Docker TCP adresi: '{value}'. Beklenen biçim: tcp://host:port");
            }
            return new DockerEndpoint(null, uri.Host, uri.Port > 0 ? uri.Port : 2375);
        }

        if (v.Contains("://", StringComparison.Ordinal))
        {
            throw new NotSupportedException(
                $"Desteklenmeyen Docker uç noktası '{value}'. TLS'li TCP desteklenmiyor; TLS'siz tcp://host:port (ör. docker-socket-proxy) veya unix:// kullanın.");
        }

        // Şemasız değer: eski DOCKER_SOCKET davranışı (soket yolu)
        return new DockerEndpoint(v, null, 0);
    }
}

public class DockerHttpTransport : IDockerHttpTransport
{
    private readonly HttpClient _httpClient;
    private readonly string? _dockerHostEnv;
    private readonly ILogger? _logger;

    public HttpClient HttpClient => _httpClient;

    public DockerHttpTransport(IConfiguration configuration, ILogger? logger = null)
    {
        _logger = logger;
        _dockerHostEnv = DockerEndpoint.ConfiguredValue(configuration);

        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(1),
            ConnectCallback = async (context, cancellationToken) => await CreateRawDockerStreamAsync(cancellationToken)
        };

        _httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost"),
            Timeout = TimeSpan.FromSeconds(15)
        };
    }

    public async Task<Stream> CreateRawDockerStreamAsync(CancellationToken cancellationToken = default)
    {
        DockerEndpoint? endpoint;
        try
        {
            endpoint = DockerEndpoint.Resolve(_dockerHostEnv);
        }
        catch (NotSupportedException ex)
        {
            _logger?.LogError("{Message}", ex.Message);
            throw;
        }

        if (endpoint is { IsTcp: true })
        {
            var tcpSocket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await tcpSocket.ConnectAsync(endpoint.TcpHost!, endpoint.TcpPort, cancellationToken);
                return new NetworkStream(tcpSocket, ownsSocket: true);
            }
            catch
            {
                tcpSocket.Dispose();
                throw;
            }
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            string[] candidatePipes = endpoint?.PipeName is { } selected
                ? [selected] : ["dockerDesktopLinuxEngine", "docker_engine"];
            foreach (var pipeName in candidatePipes)
            {
                var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                try
                {
                    await pipe.ConnectAsync(3000, cancellationToken);
                    return pipe;
                }
                catch
                {
                    pipe.Dispose();
                    if (endpoint != null || cancellationToken.IsCancellationRequested) throw;
                }
            }

            throw new InvalidOperationException("Hiçbir Windows Docker named pipe'ına bağlanılamadı.");
        }
        else
        {
            string socketPath = endpoint?.UnixSocketPath ?? "/var/run/docker.sock";

            var unixEndpoint = new UnixDomainSocketEndPoint(socketPath);
            var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);

            try
            {
                await socket.ConnectAsync(unixEndpoint, cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}
