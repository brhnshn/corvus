using System.Net.WebSockets;
using System.Text.Json;
using Corvus.Agent.Models;

namespace Corvus.Agent.Services;

public interface IAgentTunnelClient
{
    Task RunTunnelAsync(string hubUrl, string nodeKey, CancellationToken ct);
}

public class AgentTunnelClient : IAgentTunnelClient
{
    private readonly ISystemMetricCollector _metricCollector;
    private readonly IAgentDockerClient _dockerClient;

    public AgentTunnelClient(
        ISystemMetricCollector metricCollector,
        IAgentDockerClient dockerClient)
    {
        _metricCollector = metricCollector;
        _dockerClient = dockerClient;
    }

    public async Task RunTunnelAsync(string hubUrl, string nodeKey, CancellationToken ct)
    {
        // Hub URL formatlama (http -> ws, https -> wss)
        string baseWsUrl = hubUrl.Trim().TrimEnd('/');
        if (baseWsUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            baseWsUrl = "wss://" + baseWsUrl[8..];
        }
        else if (baseWsUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            baseWsUrl = "ws://" + baseWsUrl[7..];
        }

        string fullWsUrl = $"{baseWsUrl}/api/v1/agent/tunnel";

        int backoffSeconds = 2;
        var rng = new Random();

        while (!ct.IsCancellationRequested)
        {
            using var ws = new ClientWebSocket();
            ws.Options.SetRequestHeader("Authorization", $"Bearer {nodeKey}");

            try
            {
                Console.WriteLine($"[Corvus Agent] Hub'a bağlanılıyor: {fullWsUrl}...");
                await ws.ConnectAsync(new Uri(fullWsUrl), ct);
                Console.WriteLine("[Corvus Agent] Bağlantı başarılı! Canlı telemetri akışı başlatıldı.");

                // Bağlantı başarılı olduğunda backoff'u sıfırla
                backoffSeconds = 2;

                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

                // 1. Telemetri gönderim döngüsü (Her 3 saniyede bir)
                var sendTask = RunSendTelemetryLoopAsync(ws, linkedCts.Token);

                // 2. Mesaj ve RPC dinleme döngüsü

                var queue = System.Threading.Channels.Channel.CreateBounded<AgentTunnelMessage>(4);
                var receiveTask = RunReceiveLoopAsync(ws, queue.Writer, linkedCts.Token);
                var dispatchTask = DispatchRpcAsync(ws, queue.Reader, linkedCts.Token);
                await Task.WhenAny(sendTask, receiveTask, dispatchTask);
                linkedCts.Cancel();
                await Task.WhenAll(sendTask, receiveTask, dispatchTask);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Corvus Agent] Tünel bağlantı kesintisi: {ex.Message}");
            }

            // Jitter destekli üstel geri çekilme (2s -> 60s)
            int jitterMs = rng.Next(-500, 500);
            int delayMs = Math.Max(1000, (backoffSeconds * 1000) + jitterMs);
            Console.WriteLine($"[Corvus Agent] {delayMs / 1000.0:F1}s sonra yeniden bağlanılacak...");

            try
            {
                await Task.Delay(delayMs, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            backoffSeconds = Math.Min(60, backoffSeconds * 2);
        }
    }

    private readonly HashSet<string> _recentIds = [];
    private readonly Queue<string> _requestOrder = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    public static IEnumerable<byte[]> SerializeTelemetry(AgentTelemetryPayload payload)
    {
        const int size = 700 * 1024;
        var context = AgentJsonSerializerContext.Default.AgentTunnelMessage;
        var message = new AgentTunnelMessage("telemetry", null, payload);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message, context);
        if (bytes.Length <= TunnelMessageReader.MaxMessageBytes)
        {
            yield return bytes;
            yield break;
        }
        int parts = (bytes.Length + size - 1) / size;
        if (parts > 24)
        {
            // Never send a partial inventory as an authoritative empty list.
            yield return JsonSerializer.SerializeToUtf8Bytes(message with { Telemetry = payload with { Containers = null } }, context);
            yield break;
        }
        string id = Guid.NewGuid().ToString("N");
        for (int index = 0; index < parts; index++)
        {
            byte[] chunk = bytes.AsSpan(index * size, Math.Min(size, bytes.Length - index * size)).ToArray();
            yield return JsonSerializer.SerializeToUtf8Bytes(
                new AgentTunnelMessage("telemetry_part", id, null, Chunk: chunk, Part: index, Parts: parts), context);
        }
    }

    private async Task RunSendTelemetryLoopAsync(ClientWebSocket ws, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
        {
            try
            {
                var metrics = _metricCollector.CollectMetrics();
                var containers = await _dockerClient.GetContainersAsync(ct);

                var frames = SerializeTelemetry(metrics with { Containers = containers });
                await _sendLock.WaitAsync(ct);
                try
                {
                    if (ws.State == WebSocketState.Open)
                    {
                        foreach (var frame in frames)
                            await ws.SendAsync(new ArraySegment<byte>(frame), WebSocketMessageType.Text, true, ct);
                        AgentHealth.MarkAlive();
                    }
                }
                finally
                {
                    _sendLock.Release();
                }

                await Task.Delay(TimeSpan.FromSeconds(3), ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Corvus Agent] Telemetri gönderim hatası: {ex.Message}");
                break;
            }
        }
    }

    // Keep one serial RPC worker while the receiver continues to service terminal close,
    // input and resize frames during long operations (including Compose deployments).
    private async Task DispatchRpcAsync(ClientWebSocket ws,
        System.Threading.Channels.ChannelReader<AgentTunnelMessage> queue, CancellationToken ct)
    {
        await foreach (var msg in queue.ReadAllAsync(ct))
        {
            ct.ThrowIfCancellationRequested();
            var id = msg.CorrelationId!;
            DockerRpcResponse resp;
            if (!_recentIds.Add(id)) resp = new(false, "Duplicate operation.");
            else
            {
                _requestOrder.Enqueue(id);
                if (_requestOrder.Count > 512) _recentIds.Remove(_requestOrder.Dequeue());
                resp = await _dockerClient.ExecuteRpcActionAsync(msg.DockerReq!, ct);
            }
            byte[] bytes = SerializeRpcResponse(id, resp);
            await _sendLock.WaitAsync(ct);
            try
            {
                if (ws.State != WebSocketState.Open) return;
                await ws.SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, true, ct);
            }
            finally { _sendLock.Release(); }
        }
    }

    private async Task RunReceiveLoopAsync(ClientWebSocket ws,
        System.Threading.Channels.ChannelWriter<AgentTunnelMessage> queue, CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        using var assembly = new MemoryStream();
        await using var terminal = new AgentTerminal(_dockerClient as AgentDockerClient, async (frame, token) =>
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new AgentTunnelMessage("terminal", null, null, Terminal: frame),
                AgentJsonSerializerContext.Default.AgentTunnelMessage);
            await _sendLock.WaitAsync(deadline.Token);
            try { await ws.SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, true, deadline.Token); }
            finally { _sendLock.Release(); }
        }, ct);

        while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
        {
            try
            {
                // 64 KB'tan büyük mesajlar birden çok parça halinde gelir; EndOfMessage'a kadar birleştirilir
                var received = await TunnelMessageReader.ReceiveAsync(ws, buffer, assembly, ct);
                if (received.Status == TunnelReceiveStatus.Closed)
                {
                    break;
                }

                if (received.Status == TunnelReceiveStatus.TooBig)
                {
                    Console.WriteLine($"[Corvus Agent] Hub mesajı {TunnelMessageReader.MaxMessageBytes / 1024} KB sınırını aştı, tünel kapatılıyor.");
                    try { await ws.CloseAsync(WebSocketCloseStatus.MessageTooBig, "Message too large", CancellationToken.None); } catch { }
                    break;
                }

                if (received.Status == TunnelReceiveStatus.Text && received.Text != null)
                {
                    var msg = JsonSerializer.Deserialize(received.Text, AgentJsonSerializerContext.Default.AgentTunnelMessage);

                    if (msg?.Type == "terminal" && msg.Terminal is { } frame)
                    {
                        await terminal.ReceiveAsync(frame);
                        continue;
                    }
                    if (msg?.Type == "docker_req" && msg.DockerReq != null && !string.IsNullOrWhiteSpace(msg.CorrelationId))
                    {
                        if (!queue.TryWrite(msg)) break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Corvus Agent] Mesaj alma hatası: {ex.Message}");
                break;
            }
        }
    }

    // Hub 1 MiB'tan büyük mesajda tüneli kapatır; çok büyük yanıt (ör. uzun log) yerine hata yanıtı gönderilir
    public static byte[] SerializeRpcResponse(string correlationId, DockerRpcResponse response)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(
            new AgentTunnelMessage(Type: "docker_res", CorrelationId: correlationId, Telemetry: null, DockerReq: null, DockerRes: response),
            AgentJsonSerializerContext.Default.AgentTunnelMessage);

        if (bytes.Length <= TunnelMessageReader.MaxMessageBytes)
        {
            return bytes;
        }

        var tooLarge = new DockerRpcResponse(
            Success: false,
            Message: $"Response too large for the agent tunnel ({bytes.Length / 1024} KB > {TunnelMessageReader.MaxMessageBytes / 1024} KB). Request fewer log lines.");
        return JsonSerializer.SerializeToUtf8Bytes(
            new AgentTunnelMessage(Type: "docker_res", CorrelationId: correlationId, Telemetry: null, DockerReq: null, DockerRes: tooLarge),
            AgentJsonSerializerContext.Default.AgentTunnelMessage);
    }
}
