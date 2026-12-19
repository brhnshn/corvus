using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Corvus.Api.Data;
using Corvus.Api.Models;
using Corvus.Api.Services;
using Corvus.Api.Utils;

namespace Corvus.Api.Endpoints;

public static class UptimeEndpoints
{
    public static void MapUptimeEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/uptime")
            .AddEndpointFilter<CorvusAuthFilter>();

        group.MapGet("/", async (string service_id, string? range, bool? summary, int? page, HttpContext context, IUptimeRepository repo) =>
        {
            if (string.IsNullOrWhiteSpace(service_id))
            {
                return Results.BadRequest("service_id parametresi gereklidir.");
            }

            if (summary == true)
                return Results.Ok(await repo.GetSummaryAsync(service_id, range ?? "7d", ServicesEndpoints.Owner(context)));
            var checks = await repo.GetByServiceAsync(service_id, range ?? "7d", page ?? 1, ServicesEndpoints.Owner(context));
            return Results.Ok(checks);
        });

        group.MapGet("/{id}/daily-stats", async (string id, int? days, HttpContext context, IUptimeRepository repo) =>
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return Results.BadRequest("id parametresi gereklidir.");
            }

            var stats = await repo.GetDailyStatsAsync(id, Math.Clamp(days ?? 30, 1, 365), ServicesEndpoints.Owner(context));
            return Results.Ok(stats);
        });

        group.MapPost("/test-connection", async (TestConnectionRequest req) =>
        {
            var sw = Stopwatch.StartNew();
            int timeoutSec = Math.Clamp(req.TimeoutSeconds ?? 5, 1, 30);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSec));

            try
            {
                string checkType = req.CheckType?.ToLowerInvariant() ?? "http";

                if (checkType == "tcp")
                {
                    string host = "localhost";
                    int port = req.Port ?? 80;

                    if (!string.IsNullOrWhiteSpace(req.Url))
                    {
                        var trimmed = req.Url.Trim();
                        if (trimmed.StartsWith("tcp://", StringComparison.OrdinalIgnoreCase))
                        {
                            trimmed = trimmed[6..];
                        }
                        var parts = trimmed.Split(':');
                        host = parts[0];
                        if (parts.Length > 1 && int.TryParse(parts[1], out var parsedPort))
                        {
                            port = parsedPort;
                        }
                    }

                    if (SsrfGuard.IsBlockedHostOrIp(host, out var tcpSsrfErr))
                    {
                        return Results.BadRequest(new TestConnectionResponse(false, null, 0, tcpSsrfErr ?? "SSRF Engellendi"));
                    }

                    using var tcpClient = new TcpClient();
                    await tcpClient.ConnectAsync(host, port, cts.Token);
                    sw.Stop();
                    return Results.Ok(new TestConnectionResponse(
                        true,
                        null,
                        sw.ElapsedMilliseconds,
                        $"TCP bağlantısı başarılı ({host}:{port})"
                    ));
                }
                else if (checkType == "ping")
                {
                    string target = req.Url?.Trim() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(target))
                    {
                        return Results.BadRequest(new TestConnectionResponse(
                            false,
                            null,
                            0,
                            "Ping testi için geçerli bir Host veya IP adresi belirtilmelidir."
                        ));
                    }

                    if (target.StartsWith("ping://", StringComparison.OrdinalIgnoreCase))
                    {
                        target = target[7..];
                    }
                    else if (target.Contains("://", StringComparison.Ordinal))
                    {
                        try { target = new Uri(target).Host; } catch { }
                    }
                    int slashIdx = target.IndexOf('/');
                    if (slashIdx >= 0) target = target[..slashIdx];
                    int colonIdx = target.IndexOf(':');
                    if (colonIdx >= 0) target = target[..colonIdx];
                    target = target.Trim();

                    if (SsrfGuard.IsBlockedHostOrIp(target, out var pingSsrfErr))
                    {
                        return Results.BadRequest(new TestConnectionResponse(false, null, 0, pingSsrfErr ?? "SSRF Engellendi"));
                    }

                    using var ping = new Ping();
                    int timeoutMs = timeoutSec * 1000;
                    var reply = await ping.SendPingAsync(target, timeoutMs);
                    sw.Stop();

                    bool isOk = reply.Status == IPStatus.Success;
                    long rtt = isOk ? Math.Max(1, reply.RoundtripTime) : sw.ElapsedMilliseconds;

                    return Results.Ok(new TestConnectionResponse(
                        isOk,
                        null,
                        rtt,
                        isOk
                            ? $"ICMP Ping başarılı ({target}) - RTT: {rtt}ms"
                            : $"Ping başarısız ({target}): {reply.Status}"
                    ));
                }
                else
                {
                    // HTTP / HTTPS Test
                    string targetUrl = req.Url?.Trim() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(targetUrl))
                    {
                        if (req.Port.HasValue)
                        {
                            targetUrl = $"http://localhost:{req.Port.Value}";
                        }
                        else
                        {
                            return Results.BadRequest(new TestConnectionResponse(
                                false,
                                null,
                                0,
                                "Test için geçerli bir URL veya Port belirtilmelidir."
                            ));
                        }
                    }

                    if (!targetUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                        !targetUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    {
                        targetUrl = $"http://{targetUrl}";
                    }

                    if (!Uri.TryCreate(targetUrl, UriKind.Absolute, out var targetUri) ||
                        (targetUri.Scheme != Uri.UriSchemeHttp && targetUri.Scheme != Uri.UriSchemeHttps))
                    {
                        return Results.BadRequest(new TestConnectionResponse(false, null, 0, "Geçerli bir HTTP veya HTTPS adresi belirtilmelidir."));
                    }

                    if (SsrfGuard.IsBlockedHostOrIp(targetUri.DnsSafeHost, out var httpSsrfErr))
                    {
                        return Results.BadRequest(new TestConnectionResponse(false, null, 0, httpSsrfErr ?? "SSRF Engellendi"));
                    }

                    var handler = new HttpClientHandler
                    {
                        AllowAutoRedirect = false
                    };
                    if (req.IgnoreTls ?? false)
                    {
                        handler.ServerCertificateCustomValidationCallback = (_, _, _, _) => true;
                    }

                    using var client = new HttpClient(handler)
                    {
                        Timeout = TimeSpan.FromSeconds(timeoutSec)
                    };

                    using var requestMessage = new HttpRequestMessage(HttpMethod.Get, targetUrl);
                    requestMessage.Headers.UserAgent.ParseAdd("Corvus-ConnectionTester/1.0");

                    var response = await client.SendAsync(requestMessage, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                    sw.Stop();

                    int statusCode = (int)response.StatusCode;
                    bool isOk = statusCode >= 200 && statusCode < 400;

                    if (isOk && !string.IsNullOrWhiteSpace(req.ExpectedBody))
                    {
                        var (bodyOk, bodyError) = await HttpBodyValidator.ValidateAsync(response.Content, req.ExpectedBody, cts.Token);
                        if (!bodyOk)
                        {
                            return Results.Ok(new TestConnectionResponse(
                                false,
                                statusCode,
                                sw.ElapsedMilliseconds,
                                $"HTTP {statusCode} yanıtı alındı fakat {bodyError}"
                            ));
                        }
                    }

                    return Results.Ok(new TestConnectionResponse(
                        isOk,
                        statusCode,
                        sw.ElapsedMilliseconds,
                        isOk
                            ? $"Bağlantı başarılı (HTTP {statusCode} {response.StatusCode})"
                            : $"Hedef sunucu yanıt verdi fakat durum kodu: HTTP {statusCode} {response.StatusCode}"
                    ));
                }
            }
            catch (OperationCanceledException)
            {
                sw.Stop();
                return Results.Ok(new TestConnectionResponse(
                    false,
                    null,
                    sw.ElapsedMilliseconds,
                    $"Bağlantı zaman aşımına uğradı ({timeoutSec}s)"
                ));
            }
            catch (SocketException ex)
            {
                sw.Stop();
                return Results.Ok(new TestConnectionResponse(
                    false,
                    null,
                    sw.ElapsedMilliseconds,
                    $"Soket hatası: {ex.Message}"
                ));
            }
            catch (Exception ex)
            {
                sw.Stop();
                return Results.Ok(new TestConnectionResponse(
                    false,
                    null,
                    sw.ElapsedMilliseconds,
                    $"Bağlantı hatası: {ex.Message}"
                ));
            }
        });
    }
}
