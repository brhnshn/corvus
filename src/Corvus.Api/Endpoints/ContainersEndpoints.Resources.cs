using Corvus.Api.Models;
using Corvus.Api.Models.Systems;
using Corvus.Api.Services;
using Corvus.Api.Services.Systems;

namespace Corvus.Api.Endpoints;

public static partial class ContainersEndpoints
{
    private static IResult ResourceError(int code) => Results.Json(
        new GenericApiResponse(false, code switch
        {
            400 => "Geçersiz hedef, konteyner veya kaynak limiti.",
            403 => "Kaynak yönetimi için yönetici oturumu gerekiyor.",
            501 => "Ajanı güncelleyin.",
            503 => "Ajan çevrimdışı.",
            _ => "Kaynak limitleri doğrulanamadı. Tekrar denemeden önce hedefi yenileyin."
        }), CorvusJsonSerializerContext.Default.GenericApiResponse, statusCode: code);

    internal static async Task<IResult?> RemoteResourcesAsync(string target, string id,
        ResourceLimits? changes, ISystemTunnelManager tunnels, CancellationToken ct)
    {
        if (!TerminalFrame.FullId(id) || changes?.Valid() == false) return ResourceError(400);
        if (!tunnels.IsConnected(target)) return ResourceError(503);
        ct.ThrowIfCancellationRequested();
        var req = new DockerRpcRequest(changes == null ? "resources.read" : "resources.update",
            ContainerId: id, Limits: changes);
        var reply = await tunnels.SendDockerRequestAsync(target, req, TimeSpan.FromSeconds(15)).WaitAsync(ct);
        if (!reply.Success)
            return ResourceError(reply.Message?.StartsWith("Unknown action:", StringComparison.Ordinal) == true
                ? 501 : reply.Message == "invalid" ? 400 : 502);
        if (changes != null) return null;
        if (reply.Limits is not { } limits || !limits.Valid(snapshot: true)) return ResourceError(502);
        return Results.Json(new ContainerResourceUpdateRequest
        {
            CpuCores = limits.CpuCores, MemoryMb = limits.MemoryMb, MemorySwapMb = limits.MemorySwapMb,
            RestartPolicy = limits.RestartPolicy, MaximumRetryCount = limits.MaximumRetryCount
        }, CorvusJsonSerializerContext.Default.ContainerResourceUpdateRequest);
    }

    private static async Task<IResult> ReadResourcesAsync(string id, HttpContext context, IDockerService docker,
        ISystemTunnelManager tunnels, IAuthService auth, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var target = ComposeEndpoints.Target(context.Request);
        if (target == null) return ResourceError(400);
        if (target != "local-host")
        {
            if (!auth.IsAuthEnabled) return ResourceError(403);
            return await RemoteResourcesAsync(target, id, null, tunnels, ct) ?? ResourceError(502);
        }
        var inspect = await docker.InspectContainerAsync(id, ct);
        if (inspect?.HostConfig is not { } host) return Results.NotFound();
        return Results.Json(new ContainerResourceUpdateRequest
        {
            CpuCores = host.CpuLimitCores, MemoryMb = host.MemoryLimitMb,
            MemorySwapMb = host.MemorySwap < 0 ? -1 : host.MemorySwap / ResourceLimits.MiB,
            RestartPolicy = host.RestartPolicy?.Name is { Length: > 0 } name ? name : "no",
            MaximumRetryCount = host.RestartPolicy?.MaximumRetryCount ?? 0
        }, CorvusJsonSerializerContext.Default.ContainerResourceUpdateRequest);
    }
}
