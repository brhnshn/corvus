using Corvus.Api.Data;
using Corvus.Api.Models;
using Corvus.Api.Services;

namespace Corvus.Api.Endpoints;

public static class AutomationEndpoints
{
    internal static bool Matches(HttpContext ctx, string id) =>
        id is { Length: > 0 and <= 128 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') &&
        ctx.Request.Headers["X-System-Id"].Count == 1 && ctx.Request.Headers["X-System-Id"][0] == id &&
        ctx.Request.Query["systemId"].All(x => x == id);

    public static void MapAutomationEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/systems/{id}/automations").AddEndpointFilter<CorvusAuthFilter>().RequireAdmin();
        group.AddEndpointFilter(async (invocation, next) =>
        {
            var ctx = invocation.HttpContext;
            ctx.Response.Headers.CacheControl = "no-store";
            if (!ctx.RequestServices.GetRequiredService<IAuthService>().IsAuthEnabled ||
                !ctx.User.IsInRole("admin") || string.IsNullOrWhiteSpace(ctx.User.Identity?.Name)) return Results.StatusCode(403);
            if (!await ctx.RequestServices.GetRequiredService<AutomationRunner>().Admin(ctx.User.Identity!.Name!)) return Results.StatusCode(403);
            if (ctx.Request.RouteValues["id"] is not string id || !Matches(ctx, id)) return Results.BadRequest();
            return await next(invocation);
        });

        group.MapGet("", async (string id, AutomationStore store, AutomationRunner runner, CancellationToken ct) =>
        {
            var targets = await runner.Targets(id, ct);
            var page = store.Page(id) with { Online = targets != null, Targets = targets ?? [] };
            return Results.Json(page, CorvusJsonSerializerContext.Default.AutomationPage);
        });

        group.MapPost("", async Task<IResult> (string id, AutomationSpec spec, HttpContext ctx,
            AutomationStore store, AutomationRunner runner, CancellationToken ct) =>
        {
            if (!spec.Valid()) return Results.BadRequest();
            if (await runner.Targets(id, ct) is not { } targets) return Results.StatusCode(503);
            if (!targets.Any(c => c.Id == spec.ContainerId)) return Results.NotFound();
            return store.Create(id, spec, ctx.User.Identity!.Name!, AutomationRunner.Now)
                ? Ok() : Results.Conflict();
        });

        group.MapPost("/{taskId}/{operation}", async Task<IResult> (string id, string taskId, string operation,
            AutomationChange change, HttpContext ctx, AutomationStore store, AutomationRunner runner, CancellationToken ct) =>
        {
            if (!Guid.TryParseExact(taskId, "N", out _) || operation is not ("enable" or "disable" or "delete" or "run") ||
                change.Confirmation != $"{operation} {taskId}") return Results.BadRequest();
            string user = ctx.User.Identity!.Name!;
            if (operation is "run" or "enable")
            {
                var task = store.Page(id).Tasks.FirstOrDefault(t => t.Id == taskId);
                if (task == null) return Results.NotFound();
                if (task.Revision != change.Revision || task.Running) return Results.Conflict();
                if (operation == "run")
                {
                    var result = await runner.Run(task, user, ct);
                    return result == null ? Results.Conflict() : Results.Json(result, CorvusJsonSerializerContext.Default.AutomationRun);
                }
                if (await runner.Targets(id, ct) is not { } targets ||
                    !targets.Any(c => c.Id == task.Spec.ContainerId)) return Results.StatusCode(503);
            }
            return store.Change(id, taskId, change.Revision, operation, user, AutomationRunner.Now)
                ? Ok() : Results.Conflict();
        });
    }

    private static IResult Ok() => Results.Json(new GenericApiResponse(true, "OK"),
        CorvusJsonSerializerContext.Default.GenericApiResponse);
}
