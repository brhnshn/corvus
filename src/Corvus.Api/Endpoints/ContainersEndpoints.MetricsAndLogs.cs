using Corvus.Api.Data;
using Corvus.Api.Models;
using Corvus.Api.Models.Systems;
using Corvus.Api.Services;
using Corvus.Api.Services.Systems;

namespace Corvus.Api.Endpoints;

public static partial class ContainersEndpoints
{
    private static void MapMetricsAndLogsEndpoints(RouteGroupBuilder group)
    {
        group.MapPost("/prune", async (DockerPruneRequest request, IDockerService docker, CancellationToken ct) =>
        {
            var result = await docker.ExecuteSystemPruneAsync(request, ct);
            return Results.Json(result, CorvusJsonSerializerContext.Default.DockerPruneResult);
        }).RequireAdmin().AddEndpointFilter<LocalDockerFilter>();

        group.MapGet("/system-df", async (IDockerService docker, CancellationToken ct) =>
        {
            var df = await docker.GetSystemDiskUsageAsync(ct);
            return df != null 
                ? Results.Json(df, CorvusJsonSerializerContext.Default.DockerSystemDfResponse)
                : Results.Json(new GenericApiResponse(false, "Docker disk kullanım analizi alınamadı."), CorvusJsonSerializerContext.Default.GenericApiResponse, statusCode: 500);
        }).RequireAdmin().AddEndpointFilter<LocalDockerFilter>();

        group.MapPost("/prune/selective", async (DockerSelectivePruneRequest request, IDockerService docker, CancellationToken ct) =>
        {
            var result = await docker.ExecuteSelectivePruneAsync(request, ct);
            return Results.Json(result, CorvusJsonSerializerContext.Default.DockerSelectivePruneResult);
        }).RequireAdmin().AddEndpointFilter<LocalDockerFilter>();

        group.MapGet("/stats-summary", async (
            HttpContext httpContext,
            IDockerService docker,
            ITelemetryRingBuffer ringBuffer,
            ISystemRepository systemRepo,
            CancellationToken ct) =>
        {
            string? requestedSystemId = httpContext.Request.Headers["X-System-Id"].FirstOrDefault();
            if (string.IsNullOrWhiteSpace(requestedSystemId))
            {
                requestedSystemId = httpContext.Request.Query["systemId"].FirstOrDefault();
            }
            string systemId = string.IsNullOrWhiteSpace(requestedSystemId) ? "local-host" : requestedSystemId.Trim();

            if (systemId != "local-host")
            {
                var edgeContainers = ringBuffer.GetInventory(systemId) ?? await systemRepo.GetCachedContainersAsync(systemId);

                var statsDict = new Dictionary<string, ContainerStatsDto>();
                foreach (var c in edgeContainers)
                {
                    if (string.IsNullOrWhiteSpace(c.ContainerId) || c.CpuPercent == null || c.MemoryBytes == null) continue;
                    statsDict[c.ContainerId] = new ContainerStatsDto(
                        ContainerId: c.ContainerId,
                        CpuPercent: c.CpuPercent.Value,
                        MemoryUsageBytes: c.MemoryBytes.Value,
                        MemoryLimitBytes: 0,
                        MemoryPercent: 0,
                        NetworkRxBytes: 0,
                        NetworkTxBytes: 0
                    );
                }
                return Results.Json(statsDict, CorvusJsonSerializerContext.Default.DictionaryStringContainerStatsDto);
            }

            var summary = await docker.GetActiveContainersStatsSummaryAsync(ct);
            return Results.Ok(summary);
        });

        group.MapGet("/{id}/stats", async (
            string id, 
            IDockerService docker, 
            ISystemTunnelManager tunnelManager,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            string? requestedSystemId = httpContext.Request.Headers["X-System-Id"].FirstOrDefault()
                ?? httpContext.Request.Query["systemId"].FirstOrDefault();
            string systemId = string.IsNullOrWhiteSpace(requestedSystemId) ? "local-host" : requestedSystemId.Trim();

            if (systemId != "local-host")
            {
                var result = await tunnelManager.SendDockerRequestAsync(systemId, new DockerRpcRequest("stats", id));
                if (result.Success && result.Stats?.ContainerId == id)
                    return Results.Json(result.Stats, CorvusJsonSerializerContext.Default.ContainerStatsDto);
                return Results.Json(new GenericApiResponse(false, "Uzak ölçüm alınamadı."),
                    CorvusJsonSerializerContext.Default.GenericApiResponse, statusCode: 502);
            }

            var stats = await docker.GetContainerStatsAsync(id, ct);
            return stats != null 
                ? Results.Ok(stats) 
                : Results.NotFound(new GenericApiResponse(false, "Stats alınamadı veya container çalışmıyor."));
        });

        group.MapGet("/{id}/logs", async (
            string id, 
            int? tail, 
            IDockerService docker, 
            ISystemTunnelManager tunnelManager,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            string? requestedSystemId = httpContext.Request.Headers["X-System-Id"].FirstOrDefault()
                ?? httpContext.Request.Query["systemId"].FirstOrDefault();
            string systemId = string.IsNullOrWhiteSpace(requestedSystemId) ? "local-host" : requestedSystemId.Trim();

            int limit = tail.GetValueOrDefault(100);
            if (limit <= 0) limit = 100;
            if (limit > 1000) limit = 1000;

            if (systemId != "local-host")
            {
                var rpcResp = await tunnelManager.SendDockerRequestAsync(systemId, new DockerRpcRequest(Action: "logs", ContainerId: id, TailLines: limit));
                if (rpcResp.Success && rpcResp.Logs != null)
                {
                    return Results.Json(new ContainerLogsDto(id, rpcResp.Logs), CorvusJsonSerializerContext.Default.ContainerLogsDto);
                }
                return Results.Json(new GenericApiResponse(false, "Uç sunucudan loglar alınamadı."), CorvusJsonSerializerContext.Default.GenericApiResponse, statusCode: 502);
            }

            var lines = await docker.GetContainerLogsAsync(id, limit, ct);
            return Results.Json(new ContainerLogsDto(id, lines), CorvusJsonSerializerContext.Default.ContainerLogsDto);
        });

        group.MapGet("/{id}/logs/stream", StreamContainerLogsAsync)
            .AddEndpointFilter<LocalDockerFilter>();
    }

    public static async Task StreamContainerLogsAsync(string id, int? tail, HttpContext context,
        IDockerHttpClient docker, ILoggerFactory loggerFactory, CancellationToken ct)
    {
        var response = context.Response;
        response.ContentType = "text/event-stream";
        response.Headers.CacheControl = "no-store";
        response.Headers["X-Accel-Buffering"] = "no";
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct, context.RequestAborted);
        using var write = new SemaphoreSlim(1, 1);
        long sequence = 0;
        async Task Send(string payload)
        {
            await write.WaitAsync(lifetime.Token);
            try
            {
                await response.WriteAsync(payload, lifetime.Token);
                await response.Body.FlushAsync(lifetime.Token);
            }
            finally { write.Release(); }
        }

        async Task Heartbeat()
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
            try
            {
                while (await timer.WaitForNextTickAsync(lifetime.Token)) await Send(": ping\n\n");
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (IOException) { lifetime.Cancel(); }
        }

        Task ping = Task.CompletedTask;
        try
        {
            await docker.FollowLogsAsync(id, tail ?? 50, async () =>
            {
                await Send("event: ready\ndata: {}\n\n");
                ping = Heartbeat();
            }, line => Send($"id: {++sequence}\ndata: {line}\n\n"), lifetime.Token);
            await Send("event: closed\ndata: eof\n\n");
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            loggerFactory.CreateLogger("DockerLogs").LogWarning(ex, "Docker log stream ended unexpectedly.");
            if (!lifetime.IsCancellationRequested)
            {
                try { await Send("event: closed\ndata: error\n\n"); }
                catch (Exception error) when (error is IOException or OperationCanceledException) { }
            }
        }
        finally
        {
            lifetime.Cancel();
            await ping;
        }
    }
}
