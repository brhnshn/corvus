using Corvus.Api.Models;
using Corvus.Api.Models.Systems;
using Corvus.Api.Services;
using Corvus.Api.Services.Systems;
using Corvus.Shared;

namespace Corvus.Api.Endpoints;

public sealed record DockerAssetInventory(string SystemId, string Kind, DockerAsset[] Items);

public static partial class SystemsEndpoints
{
    internal static async Task<IResult> ReadDockerInventoryAsync(string id, string kind, HttpContext context,
        IDockerHttpClient docker, ISystemTunnelManager tunnels, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (DockerAssets.PathFor(kind) == null || string.IsNullOrWhiteSpace(id) || id.Length > 128 ||
            id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')) ||
            context.Request.Headers["X-System-Id"].Concat(context.Request.Query["systemId"]).Any(value => value != id))
            return Results.StatusCode(400);
        DockerAsset[] items;
        if (id == "local-host")
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(12));
            try { items = await docker.ListAssetsAsync(kind, timeout.Token); }
            catch (Exception) when (!ct.IsCancellationRequested) { return Results.StatusCode(503); }
        }
        else
        {
            if (!tunnels.IsConnected(id)) return Results.StatusCode(503);
            var result = await tunnels.SendDockerRequestAsync(id, new DockerRpcRequest("inventory." + kind),
                TimeSpan.FromSeconds(15)).WaitAsync(ct);
            if (!result.Success && (result.Message is "ContainerId is required." or "Docker socket not found on agent host." ||
                result.Message?.StartsWith("Unknown action:", StringComparison.Ordinal) == true))
                return Results.StatusCode(501);
            if (!result.Success || result.Assets is not { Length: <= DockerAssets.MaxRows } rows ||
                rows.Any(row => !DockerAssets.Valid(kind, row))) return Results.StatusCode(502);
            items = rows;
        }
        return Results.Json(new DockerAssetInventory(id, kind, items),
            CorvusJsonSerializerContext.Default.DockerAssetInventory);
    }
}
