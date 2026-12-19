using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Corvus.Agent.Models;

namespace Corvus.Agent.Services;

// Docker over a Unix domain socket. HttpClient validates HTTP status, framing and content length.
public partial class AgentDockerClient
{
    private async Task<string> SendDockerHttpAsync(string method, string path, CancellationToken ct)
    {
        byte[] rawBody = await SendDockerHttpRawAsync(method, path, ct);
        return Encoding.UTF8.GetString(rawBody);
    }

    private HttpClient NewDockerClient() => new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            ConnectCallback = async (_, token) =>
            {
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    await socket.ConnectAsync(new UnixDomainSocketEndPoint(_socketPath), token);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
        }) { BaseAddress = new Uri("http://localhost/") };

    private async Task<byte[]> SendDockerHttpRawAsync(string method, string path, CancellationToken ct,
        byte[]? json = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        using var http = NewDockerClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (json != null)
        {
            request.Content = new ByteArrayContent(json);
            request.Content.Headers.ContentType = new("application/json");
        }
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        if (response.StatusCode == System.Net.HttpStatusCode.NotModified && method == "POST"
            && (path.EndsWith("/start", StringComparison.Ordinal) || path.EndsWith("/stop", StringComparison.Ordinal)))
            return [];
        response.EnsureSuccessStatusCode();
        int maxBytes = path is "/images/json" or "/networks" or "/volumes" ? Corvus.Shared.DockerAssets.MaxBytes :
            path != HostTools.InventoryProbe && path.StartsWith("/containers/json", StringComparison.Ordinal) ? 8 * 1024 * 1024 : 1024 * 1024;
        await response.Content.LoadIntoBufferAsync(maxBytes, deadline.Token);
        return await response.Content.ReadAsByteArrayAsync(deadline.Token);
    }

    private static List<string> DemuxDockerStream(ReadOnlySpan<byte> buffer)
    {
        var lines = new List<string>();
        int offset = 0;
        bool detectedMultiplexed = false;

        while (offset + 8 <= buffer.Length)
        {
            byte streamType = buffer[offset];
            byte b1 = buffer[offset + 1];
            byte b2 = buffer[offset + 2];
            byte b3 = buffer[offset + 3];

            // Docker 8-byte frame header (streamType: 1=stdout, 2=stderr)
            if ((streamType == 1 || streamType == 2) && b1 == 0 && b2 == 0 && b3 == 0)
            {
                int payloadSize = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(buffer.Slice(offset + 4, 4));

                if (payloadSize >= 0 && offset + 8 + payloadSize <= buffer.Length)
                {
                    detectedMultiplexed = true;
                    var payloadSpan = buffer.Slice(offset + 8, payloadSize);
                    string text = Encoding.UTF8.GetString(payloadSpan);
                    using var reader = new StringReader(text);
                    string? line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (!string.IsNullOrWhiteSpace(line))
                        {
                            lines.Add(line);
                        }
                    }
                    offset += 8 + payloadSize;
                    continue;
                }
            }

            break;
        }

        if (!detectedMultiplexed && buffer.Length > 0)
        {
            string raw = Encoding.UTF8.GetString(buffer);
            using var reader = new StringReader(raw);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (!string.IsNullOrWhiteSpace(line))
                {
                    lines.Add(line);
                }
            }
        }

        return lines;
    }
}
