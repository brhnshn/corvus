using System.Buffers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Corvus.Api.Data;
using Corvus.Api.Models;
using Corvus.Api.Models.Systems;
using Corvus.Api.Services.Systems;

namespace Corvus.Api.Endpoints;

public static class AgentTunnelEndpoints
{
    private static readonly TimeSpan ReceiveIdleTimeout = TimeSpan.FromSeconds(90);
    private const int MaxMessageBytes = 1024 * 1024;

    public static void MapAgentTunnelEndpoints(this IEndpointRouteBuilder app)
    {
        // Outbound WSS tunnel endpoint: Uç sunucudaki ajan buraya bağlanır
        app.Map("/api/v1/agent/tunnel", async (
            HttpContext context,
            ISystemAuthService authService,
            ISystemRepository systemRepo,
            IServiceScopeFactory scopeFactory,
            ITelemetryRingBuffer ringBuffer,
            ISystemTunnelManager tunnelManager,
            ILoggerFactory loggerFactory) =>
        {
            var logger = loggerFactory.CreateLogger("AgentTunnelEndpoints");

            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsync("WebSocket connection required.");
                return;
            }

            // 1. Authenticate Token from Authorization header or Query string
            string? authHeader = context.Request.Headers.Authorization.ToString();
            if (string.IsNullOrWhiteSpace(authHeader))
            {
                authHeader = context.Request.Query["token"].ToString();
            }

            var (isValid, system) = await authService.AuthenticateBearerTokenAsync(authHeader ?? "");
            if (!isValid || system == null)
            {
                logger.LogWarning("Agent tunnel el sıkışma reddedildi: Geçersiz veya iptal edilmiş token. IP: {Ip}",
                    context.Connection.RemoteIpAddress);
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            // 2. Accept WebSocket connection
            using var webSocket = await context.WebSockets.AcceptWebSocketAsync();
            string systemId = system.Id;

            tunnelManager.RegisterTunnel(systemId, webSocket);

            // Sıfır-tahsisli (zero-allocation) ArrayPool bellek tamponu
            byte[] buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
            MemoryStream? fragmentStream = null;
            var assembly = new TelemetryAssembly();

            try
            {
                string clientIp = context.Connection.RemoteIpAddress?.ToString() ?? system.IpAddress ?? "";
                string nowUtc = DateTime.UtcNow.ToString("o");
                await systemRepo.UpdateStatusAsync(systemId, "online", nowUtc);

                logger.LogInformation("Agent tunnel açıldı: {SystemName} ({SystemId}) IP: {Ip}",
                    system.Name, systemId, clientIp);

                while (webSocket.State == WebSocketState.Open && !context.RequestAborted.IsCancellationRequested)
                {
                    using var receiveCts = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
                    receiveCts.CancelAfter(ReceiveIdleTimeout);

                    var result = await webSocket.ReceiveAsync(new ArraySegment<byte>(buffer), receiveCts.Token);

                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        break;
                    }

                    if (result.MessageType == WebSocketMessageType.Text)
                    {
                        if (fragmentStream == null && result.EndOfMessage)
                        {
                            if (result.Count > 0)
                            {
                                // String nesnesi üretmeden doğrudan ReadOnlySpan<byte> üzerinden sıfır tahsisle ayrıştır
                                await ProcessTextMessageAsync(buffer.AsMemory(0, result.Count), systemId, ringBuffer, scopeFactory, tunnelManager, logger, assembly, webSocket);
                            }
                            continue;
                        }

                        fragmentStream ??= new MemoryStream();
                        if (fragmentStream.Length + result.Count > MaxMessageBytes)
                        {
                            logger.LogWarning("Agent tunnel mesaj boyutu sınırı aşıldı ({SystemId}), bağlantı kapatılıyor.", systemId);
                            await webSocket.CloseAsync(WebSocketCloseStatus.MessageTooBig, "Message too large", CancellationToken.None);
                            break;
                        }

                        if (result.Count > 0)
                        {
                            fragmentStream.Write(buffer, 0, result.Count);
                        }

                        if (result.EndOfMessage)
                        {
                            if (fragmentStream.TryGetBuffer(out var seg) && seg.Count > 0)
                            {
                                await ProcessTextMessageAsync(seg.AsMemory(), systemId, ringBuffer, scopeFactory, tunnelManager, logger, assembly, webSocket);
                            }
                            fragmentStream.SetLength(0);
                        }
                    }
                    else if (result.MessageType == WebSocketMessageType.Binary)
                    {
                        // Binary PTY framing for xterm.js (Opcode 0x01: Data, 0x02: Resize, 0x03: Close)
                        // Binary paketler terminal oturumuna iletilebilir
                    }
                }
            }
            catch (OperationCanceledException)
            {
                logger.LogInformation("Agent tunnel zaman aşımı veya iptal nedeniyle kapatıldı: {SystemId}", systemId);
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Agent tunnel bağlantı akışında hata: {SystemId}", systemId);
            }
            finally
            {
                fragmentStream?.Dispose();
                ArrayPool<byte>.Shared.Return(buffer);
                tunnelManager.UnregisterTunnel(systemId, webSocket);
                logger.LogInformation("Agent tunnel kapandı: {SystemId}", systemId);

                await MarkClosedIfNotReplacedAsync(systemId, tunnelManager, systemRepo);
            }
        });
    }

    // Son görülme saatini koru, ancak durumu degraded'a bırak. Ajan yeniden bağlandıysa eski bağlantının
    // kapanışı yeni tünelin yazdığı "online" durumunu ezmemeli (yarı açık eski soket yeni kayıtla değiştirildiğinde)
    public static async Task MarkClosedIfNotReplacedAsync(string systemId, ISystemTunnelManager tunnelManager, ISystemRepository systemRepo)
    {
        if (tunnelManager.IsConnected(systemId))
        {
            return;
        }

        try
        {
            await systemRepo.UpdateStatusAsync(systemId, "degraded", DateTime.UtcNow.ToString("o"));
            if (tunnelManager.IsConnected(systemId))
                await systemRepo.UpdateStatusAsync(systemId, "online", DateTime.UtcNow.ToString("o"));
        }
        catch { }
    }

    private static async Task ProcessTextMessageAsync(
        ReadOnlyMemory<byte> utf8Json,
        string systemId,
        ITelemetryRingBuffer ringBuffer,
        IServiceScopeFactory scopeFactory,
        ISystemTunnelManager tunnelManager,
        ILogger logger, TelemetryAssembly assembly, WebSocket socket)
    {
        try
        {
            if (tunnelManager.GetActiveSocket(systemId) != socket) return;
            var msg = assembly.Read(utf8Json);
            if (msg == null) return;

            if (msg.Type == "telemetry" && msg.Telemetry != null)
            {
                var tel = msg.Telemetry;
                long unixSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

                var point = new SystemTelemetryPoint(
                    timestampUnixSeconds: unixSec,
                    cpuPercent: tel.CpuPercent,
                    cpuCores: tel.CpuCores,
                    ramUsedBytes: tel.RamUsedBytes,
                    ramTotalBytes: tel.RamTotalBytes,
                    diskUsedBytes: tel.DiskUsedBytes,
                    diskTotalBytes: tel.DiskTotalBytes,
                    netRxBytesSec: tel.NetRxBytesSec,
                    netTxBytesSec: tel.NetTxBytesSec,
                    loadAvg1m: tel.LoadAvg1m,
                    loadAvg5m: tel.LoadAvg5m,
                    loadAvg15m: tel.LoadAvg15m
                );

                if (tel.Containers != null)
                    foreach (var container in tel.Containers) container.SystemId = systemId;
                ringBuffer.Push(systemId, in point, tel.Containers);

                // Await each frame before consuming the next one to preserve order and bound memory.
                using var scope = scopeFactory.CreateScope();
                var repo = scope.ServiceProvider.GetRequiredService<ISystemRepository>();
                await repo.UpdateStatusAsync(systemId, "online", DateTime.UtcNow.ToString("o"));
                if (tel.Containers != null)
                    await repo.UpsertContainersCacheAsync(systemId, tel.Containers);
            }
            else if (msg.Type == "terminal" && msg.Terminal is { } frame)
            {
                var connection = tunnelManager.GetConnection(systemId);
                if (connection != null && connection.Socket == socket)
                    connection.Terminal?.Receive(frame);
            }
            else if (msg.Type == "docker_res" && !string.IsNullOrWhiteSpace(msg.CorrelationId) && msg.DockerRes != null)
            {
                tunnelManager.HandleRpcResponse(systemId, socket, msg.CorrelationId, msg.DockerRes);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Agent mesajı işlenemedi.");
        }
    }
}
