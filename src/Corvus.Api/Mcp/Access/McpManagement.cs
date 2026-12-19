using System.Text.Json;
using System.Text.Json.Nodes;
using Corvus.Api.Mcp.Catalog;
using Corvus.Api.Services;
using static Corvus.Api.Mcp.McpStore;

namespace Corvus.Api.Mcp;

public static class McpManagement
{
    private static string Actor(HttpContext ctx) => ctx.User.Identity!.Name!;
    private static IResult Error(string message, int code = 400) =>
        Results.Text(new JsonObject { ["error"] = message }.ToJsonString(), "application/json", statusCode: code);
    private static IResult Changed(bool ok) => ok ? Results.Text("""{"success":true}""", "application/json")
        : Error("Kayıt bulunamadı veya değişti.", 409);

    public static void MapMcpAccess(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/mcp").AddEndpointFilter<CorvusAuthFilter>().RequireAdmin();
        group.AddEndpointFilter(async (invocation, next) =>
        {
            var ctx = invocation.HttpContext;
            var req = ctx.Request;
            ctx.Response.Headers.CacheControl = "no-store";
            if (McpAccess.Binding != null || !ctx.User.IsInRole("admin") || string.IsNullOrWhiteSpace(ctx.User.Identity?.Name) ||
                req.Headers.Authorization.ToString().StartsWith("Bearer cmcp_", StringComparison.OrdinalIgnoreCase) ||
                req.Headers.TryGetValue("Origin", out var origin) &&
                    !string.Equals(origin.ToString(), $"{req.Scheme}://{req.Host}", StringComparison.OrdinalIgnoreCase) ||
                !ctx.RequestServices.GetRequiredService<McpAccess>().Admin(Actor(ctx)))
                return Error("Yönetici oturumu gerekli.", 403);
            return await next(invocation);
        });

        group.MapGet("/catalog", () => Results.Json(McpCatalog.All.Select(op =>
            new McpDescriptor(op.Id, op.Method, op.Route, op.Description, op.Targeted, op.HighRisk,
                op.ReadOnly, op.LongRunning, op.Terminal, op.ResourceScoped, McpAccess.MandatoryApproval(op), op.LocalOnly, McpAccess.RequiresAllSystems(op), op.RemoteOnly)).ToArray(),
            Json.McpDescriptorArray));
        group.MapGet("/connections", (McpAccess access, HttpContext ctx) =>
            Results.Json(access.Connections(Actor(ctx)), Json.McpConnectionArray));
        group.MapPost("/connections", (McpAccess access, HttpContext ctx) => Save(access, ctx, null));
        group.MapPut("/connections/{id}", (string id, McpAccess access, HttpContext ctx) => Save(access, ctx, id));
        group.MapDelete("/connections/{id}", (string id, McpAccess access, HttpContext ctx) =>
            Changed(access.Revoke(Actor(ctx), id)));
        group.MapGet("/approvals", (McpAccess access, HttpContext ctx) =>
            Results.Json(access.Approvals(Actor(ctx)), Json.McpApprovalArray));
        group.MapPost("/approvals/{id}/approve", (string id, McpAccess access, HttpContext ctx) =>
            Changed(access.Decide(Actor(ctx), id, true)));
        group.MapPost("/approvals/{id}/deny", (string id, McpAccess access, HttpContext ctx) =>
            Changed(access.Decide(Actor(ctx), id, false)));
        group.MapGet("/audit", (McpAccess access) => Results.Json(access.Log(), Json.McpAuditArray));
    }

    private static async Task<IResult> Save(McpAccess access, HttpContext ctx, string? id)
    {
        if (!ctx.Request.HasJsonContentType()) return Error("JSON gerekli.", 415);
        try
        {
            var grant = await JsonSerializer.DeserializeAsync(ctx.Request.Body, Json.McpGrant, ctx.RequestAborted);
            if (grant != null && access.Save(Actor(ctx), grant, id) is { } result)
                return Results.Json(result, Json.McpCreated);
        }
        catch (JsonException) { }
        return Error("İzinler, süre veya kayıt sürümü geçersiz.");
    }
}
