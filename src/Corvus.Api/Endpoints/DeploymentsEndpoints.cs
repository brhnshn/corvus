using Corvus.Api.Data;
using Corvus.Api.Models;
using Corvus.Api.Models.Deployments;
using Corvus.Api.Services;
using Corvus.Api.Services.Deployments;

namespace Corvus.Api.Endpoints;

public static class DeploymentsEndpoints
{
    public static void MapDeploymentsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/deployments")
            .AddEndpointFilter<CorvusAuthFilter>();

        // 1. Son Dağıtımları Listele
        group.MapGet("/", async (string? targetId, int? limit, IDeploymentRepository repo, CancellationToken ct) =>
        {
            int take = limit.HasValue && limit.Value > 0 ? Math.Min(limit.Value, 100) : 50;
            var list = await repo.GetRecentDeploymentsAsync(targetId, take);
            return Results.Json(list, CorvusJsonSerializerContext.Default.ListDeploymentRecord);
        });

        // 2. Tekil Dağıtım Detayı
        group.MapGet("/{id}", async (string id, IDeploymentRepository repo, CancellationToken ct) =>
        {
            var item = await repo.GetByIdAsync(id);
            if (item == null)
            {
                return Results.Json(new DeploymentErrorResponse("Dağıtım kaydı bulunamadı."),
                    CorvusJsonSerializerContext.Default.DeploymentErrorResponse, statusCode: 404);
            }
            return Results.Json(item, CorvusJsonSerializerContext.Default.DeploymentRecord);
        });

        // 3. SSE Canlı Log ve Durum Akışı (Token URL query veya header ile yetkilendirilebilir, SSE stream)
        app.MapGet("/api/deployments/{id}/stream", async (string id, HttpContext context, IDeploymentEngine engine, CancellationToken ct) =>
        {
            context.Response.Headers.ContentType = "text/event-stream";
            context.Response.Headers.CacheControl = "no-cache";
            context.Response.Headers["X-Accel-Buffering"] = "no";

            if (context.Request.Protocol.StartsWith("HTTP/1", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.Headers.Connection = "keep-alive";
            }

            var writeLock = new SemaphoreSlim(1, 1);

            async Task SendDataAsync(string data, CancellationToken token)
            {
                await writeLock.WaitAsync(token);
                try
                {
                    await context.Response.WriteAsync(data, token);
                    await context.Response.Body.FlushAsync(token);
                }
                catch (IOException)
                {
                    // Bağlantı istemci tarafından kesildiğinde sessizce çık
                }
                finally
                {
                    writeLock.Release();
                }
            }

            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var pingTask = Task.Run(async () =>
            {
                while (!linkedCts.Token.IsCancellationRequested)
                {
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(15), linkedCts.Token);
                        await SendDataAsync(": ping\n\n", linkedCts.Token);
                    }
                    catch
                    {
                        break;
                    }
                }
            }, linkedCts.Token);

            try
            {
                await foreach (var msg in engine.SubscribeStreamAsync(id, linkedCts.Token))
                {
                    await SendDataAsync($"data: {msg.DataJson}\n\n", linkedCts.Token);
                }
            }
            catch (OperationCanceledException)
            {
                // Normal çıkış
            }
            finally
            {
                linkedCts.Cancel();
                try { await pingTask; } catch { }
            }
        }).AddEndpointFilter<CorvusAuthFilter>();

        // 4. Panelden Tek Tıkla Dağıtım Başlatma
        app.MapPost("/api/containers/{id}/deploy", async (
            string id,
            IDeploymentEngine engine,
            HttpContext context,
            CancellationToken ct) =>
        {
            try
            {
                string triggeredBy = context.User?.Identity?.Name ?? "web_ui";
                var record = await engine.StartDeploymentAsync(id, "manual_ui", triggeredBy, pullLatest: true, ct);

                var response = new DeploymentTriggerResponse(
                    record.Id,
                    record.TargetId,
                    record.Status,
                    "Deployment queued successfully."
                );

                return Results.Json(response, CorvusJsonSerializerContext.Default.DeploymentTriggerResponse, statusCode: 202);
            }
            catch (InvalidOperationException ex)
            {
                return Results.Json(new DeploymentErrorResponse(ex.Message),
                    CorvusJsonSerializerContext.Default.DeploymentErrorResponse, statusCode: 409);
            }
            catch (KeyNotFoundException ex)
            {
                return Results.Json(new DeploymentErrorResponse(ex.Message),
                    CorvusJsonSerializerContext.Default.DeploymentErrorResponse, statusCode: 404);
            }
            catch (Exception ex)
            {
                return Results.Json(new DeploymentErrorResponse($"Dağıtım başlatılamadı: {ex.Message}"),
                    CorvusJsonSerializerContext.Default.DeploymentErrorResponse, statusCode: 500);
            }
        }).AddEndpointFilter<CorvusAuthFilter>().RequireAdmin().AddEndpointFilter<LocalDockerFilter>();

        // 5. Sıfırdan Dağıtım Başlatma (Deploy from Scratch)
        group.MapPost("/scratch", async (
            ScratchDeploymentRequest request,
            IDeploymentEngine engine,
            HttpContext context,
            CancellationToken ct) =>
        {
            try
            {
                string triggeredBy = context.User?.Identity?.Name ?? "web_ui";
                var record = await engine.StartScratchDeploymentAsync(request, triggeredBy, ct);

                var response = new DeploymentTriggerResponse(
                    record.Id,
                    record.TargetName,
                    record.Status,
                    "Scratch deployment queued successfully."
                );

                return Results.Json(response, CorvusJsonSerializerContext.Default.DeploymentTriggerResponse, statusCode: 202);
            }
            catch (ArgumentException ex)
            {
                return Results.Json(new DeploymentErrorResponse(ex.Message),
                    CorvusJsonSerializerContext.Default.DeploymentErrorResponse, statusCode: 400);
            }
            catch (InvalidOperationException ex)
            {
                return Results.Json(new DeploymentErrorResponse(ex.Message),
                    CorvusJsonSerializerContext.Default.DeploymentErrorResponse, statusCode: 409);
            }
            catch (Exception ex)
            {
                return Results.Json(new DeploymentErrorResponse($"Sıfırdan dağıtım başlatılamadı: {ex.Message}"),
                    CorvusJsonSerializerContext.Default.DeploymentErrorResponse, statusCode: 500);
            }
        }).RequireAdmin().AddEndpointFilter<LocalDockerFilter>();

        // 6. Konteyner Bağlantı ve Sağlık Testi
        group.MapGet("/containers/test-connection/{id}", async (
            string id,
            IDockerHttpClient dockerClient,
            CancellationToken ct) =>
        {
            var inspect = await dockerClient.InspectContainerAsync(id, ct);
            if (inspect == null)
            {
                return Results.Json(new DeploymentErrorResponse($"Konteyner bulunamadı: {id}"),
                    CorvusJsonSerializerContext.Default.DeploymentErrorResponse, statusCode: 404);
            }

            string name = (inspect.Name ?? "").TrimStart('/');
            bool isRunning = inspect.State?.Running == true;
            string status = inspect.State?.Status ?? (isRunning ? "running" : "stopped");
            string? health = inspect.State?.Health?.Status;

            // IP Çözümleme
            string? ip = inspect.NetworkSettings?.IPAddress;
            if (string.IsNullOrWhiteSpace(ip) && inspect.NetworkSettings?.Networks != null)
            {
                ip = inspect.NetworkSettings.Networks.Values.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n.IPAddress))?.IPAddress;
            }

            // Portlar
            var exposed = new List<string>();
            if (inspect.NetworkSettings?.Ports != null)
            {
                foreach (var (k, v) in inspect.NetworkSettings.Ports)
                {
                    if (v != null && v.Count > 0)
                    {
                        var host = v[0];
                        exposed.Add($"{host.HostPort}->{k}");
                    }
                    else
                    {
                        exposed.Add(k);
                    }
                }
            }

            bool canConnect = isRunning;
            string msg = isRunning
                ? (health == "unhealthy" ? "Konteyner çalışıyor ancak sağlık testi (healthcheck) başarısız!" : "Konteyner sağlıklı şekilde çalışıyor ve ağ üzerinden erişilebilir durumda.")
                : "Konteyner şu anda durdurulmuş vaziyette.";

            var result = new ContainerConnectionTestResult(
                id,
                name,
                isRunning,
                status,
                health,
                ip,
                exposed,
                canConnect,
                msg
            );

            return Results.Json(result, CorvusJsonSerializerContext.Default.ContainerConnectionTestResult);
        }).RequireAdmin();

        // 7. Webhook Belirteci Bilgisi (Yoksa otomatik güvenli belirteç oluşturur)
        group.MapGet("/webhook-token", async (
            ISettingsRepository settingsRepo,
            CancellationToken ct) =>
        {
            var settings = await settingsRepo.GetAllAsync();
            string? token = null;
            if (settings.TryGetValue("deploy_webhook_token", out var dbToken) && !string.IsNullOrWhiteSpace(dbToken))
            {
                token = dbToken;
            }
            token ??= Environment.GetEnvironmentVariable("CORVUS_DEPLOY_TOKEN");

            if (string.IsNullOrWhiteSpace(token))
            {
                token = $"crd_{Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant()}";
                await settingsRepo.SetAsync("deploy_webhook_token", token);
            }

            return Results.Json(new DeployWebhookInfoResponse(token),
                CorvusJsonSerializerContext.Default.DeployWebhookInfoResponse);
        }).RequireAdmin();
    }
}
