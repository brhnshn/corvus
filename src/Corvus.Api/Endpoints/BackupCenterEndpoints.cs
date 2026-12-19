using Corvus.Api.Data;
using Corvus.Api.Models;
using Corvus.Api.Services;
using Corvus.Api.Services.Backups;
using Microsoft.Data.Sqlite;

namespace Corvus.Api.Endpoints;

public static class BackupCenterEndpoints
{
    private sealed record AuditAction(string Name);

    internal static async ValueTask<object?> Audited(IActivityLogRepository audit, string actor, string action,
        string? id, Func<ValueTask<object?>> execute)
    {
        string operation = Guid.NewGuid().ToString("N");
        Task Record(string status) => audit.InsertAsync(new ActivityLogEntry
        {
            Id = $"{operation}:{status}", ActorUsername = actor, SystemId = "local-host", Category = "backup",
            ActionType = $"backup_{action}_{status}", TargetResource = HubBackups.ValidId(id) ? id! : "Hub"
        });

        await Record("started");
        object? result = null;
        string outcome = "unconfirmed";
        try
        {
            result = await execute();
            outcome = result is IStatusCodeHttpResult { StatusCode: >= 400 } ? "rejected" : action switch
            {
                "restore" => "staged",
                "download" => "prepared",
                _ => "completed"
            };
            return result;
        }
        finally
        {
            try { await Record(outcome); }
            catch
            {
                if (result is Microsoft.AspNetCore.Http.HttpResults.FileStreamHttpResult file)
                    await file.FileStream.DisposeAsync();
                throw;
            }
        }
    }

    internal static bool Local(HttpRequest request) =>
        request.Headers["X-System-Id"] is { Count: 1 } target && target[0] == "local-host" &&
        request.Query["systemId"].All(id => id == "local-host");

    public static void MapBackupCenter(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/backups").RequireAdmin()
            .AddEndpointFilter<CorvusAuthFilter>()
            .AddEndpointFilter(async (invocation, next) =>
            {
                var context = invocation.HttpContext;
                context.Response.Headers.CacheControl = "no-store";
                if (!Local(context.Request)) return Results.BadRequest();
                if (!context.RequestServices.GetRequiredService<IAuthService>().IsAuthEnabled ||
                    !string.Equals(context.Items["Corvus_Role"] as string, "admin", StringComparison.OrdinalIgnoreCase))
                    return Results.StatusCode(403);
                var backups = context.RequestServices.GetRequiredService<HubBackups>();
                if (!backups.Enabled && (context.Request.Method != "GET" || context.Request.Path.Value?.TrimEnd('/') != "/api/v1/backups"))
                    return Results.StatusCode(503);
                if (!backups.Gate.Wait(0)) return Results.StatusCode(429);
                var log = context.RequestServices.GetRequiredService<ILogger<HubBackups>>();
                try
                {
                    var action = context.GetEndpoint()?.Metadata.GetMetadata<AuditAction>();
                    if (action == null) return await next(invocation);
                    if (context.Items["Corvus_User"] is not string actor) return Results.StatusCode(403);
                    log.LogInformation("Hub backup request {Action} by {Actor}", action.Name, actor);
                    return await Audited(context.RequestServices.GetRequiredService<IActivityLogRepository>(),
                        actor, action.Name, context.Request.RouteValues["id"] as string, () => next(invocation));
                }
                catch (FileNotFoundException) { return Results.NotFound(); }
                catch (InvalidOperationException) { return Results.Conflict(); }
                catch (InvalidDataException) { return Results.StatusCode(422); }
                catch (SqliteException ex) { return Results.StatusCode(ex.SqliteErrorCode == 13 ? 507 : 422); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                {
                    log.LogError("Backup storage error ({Error}).", ex.GetType().Name);
                    return Results.StatusCode(503);
                }
                finally { backups.Gate.Release(); }
            });

        group.MapGet("/", (HubBackups backups) => View(backups));
        group.MapPost("/", (HubBackups backups) =>
        {
            backups.Capture();
            return View(backups);
        }).WithMetadata(new AuditAction("create"));
        group.MapPut("/policy", (BackupPolicy policy, HubBackups backups) =>
        {
            if (!HubBackups.ValidPolicy(policy)) return Results.BadRequest();
            backups.Configure(policy);
            return View(backups);
        }).WithMetadata(new AuditAction("policy"));
        group.MapGet("/{id}/download", (string id, HubBackups backups) =>
            Results.File(backups.Download(id), "application/x-sqlite3", "corvus-" + id + ".db")).WithMetadata(new AuditAction("download"));
        group.MapPost("/{id}/verify", (string id, HubBackups backups) =>
            Results.Json(backups.Verify(id), CorvusJsonSerializerContext.Default.SnapshotInfo)).WithMetadata(new AuditAction("verify"));
        group.MapPost("/{id}/restore", (string id, RestoreRequest input, HubBackups backups) =>
        {
            backups.Stage(id, input);
            return View(backups);
        }).WithMetadata(new AuditAction("restore"));
        group.MapDelete("/pending", (HubBackups backups) =>
        {
            backups.Cancel();
            return View(backups);
        }).WithMetadata(new AuditAction("cancel"));
    }

    private static IResult View(HubBackups backups) =>
        Results.Json(backups.View(), CorvusJsonSerializerContext.Default.BackupView);
}
