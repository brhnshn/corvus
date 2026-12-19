using Corvus.Api.Data;
using Corvus.Api.Models;
using Corvus.Api.Services;
using Corvus.Api.Services.Uptime;

namespace Corvus.Api.Endpoints;

public static class ServicesEndpoints
{
    internal static string? Owner(HttpContext context)
    {
        if (context.Features.Get<Mcp.McpPrincipal>() == null) return null;
        var target = context.Request.Headers["X-System-Id"];
        return target.Count == 1 && !string.IsNullOrWhiteSpace(target[0])
            ? target[0]! : throw new InvalidOperationException("Missing service owner");
    }

    public static void MapServicesEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/services")
            .AddEndpointFilter<CorvusAuthFilter>();

        group.MapGet("/", async (HttpContext httpContext, string? systemId, IServicesRepository repo) =>
        {
            var effectiveSystemId = systemId;
            if (string.IsNullOrWhiteSpace(effectiveSystemId) && httpContext.Request.Headers.TryGetValue("X-System-Id", out var headerVal))
            {
                effectiveSystemId = headerVal.ToString();
            }

            var services = await repo.GetAllAsync(effectiveSystemId);
            return Results.Ok(services);
        });

        group.MapGet("/{id}", async (string id, HttpContext context, IServicesRepository repo) =>
        {
            var service = await repo.GetByIdAsync(id, Owner(context));
            return service != null ? Results.Ok(service) : Results.NotFound();
        });

        group.MapPost("/", async (CreateServiceRequest request, HttpContext httpContext, IServicesRepository repo) =>
        {
            if (string.IsNullOrWhiteSpace(request.Name))
            {
                return Results.BadRequest(new GenericApiResponse(false, "Servis adı boş olamaz."));
            }

            if (request.IsPublic == true && request.IsUptimeEnabled == false)
            {
                return Results.BadRequest(new GenericApiResponse(false, "Uptime sağlık takibi aktif olmayan servisler durum sayfasına eklenemez."));
            }

            // Uptime denetimi yapılacaksa hedef URL ve HTTP metodu kayıttan önce doğrulanır
            if (request.IsUptimeEnabled ?? true)
            {
                string? checkError = ServiceCheckConfigValidator.Validate(request.CheckType ?? "http", request.Url, request.HealthCheckUrl, request.HttpMethod);
                if (checkError != null)
                {
                    return Results.BadRequest(new GenericApiResponse(false, checkError));
                }
            }

            var effectiveSystemId = request.SystemId;
            if (string.IsNullOrWhiteSpace(effectiveSystemId) && httpContext.Request.Headers.TryGetValue("X-System-Id", out var headerVal))
            {
                effectiveSystemId = headerVal.ToString();
            }

            var created = await repo.CreateManualAsync(request, effectiveSystemId);
            return Results.Created($"/api/services/{created.Id}", created);
        }).RequireAdmin();

        group.MapPut("/{id}", async (string id, UpdateServiceRequest request, HttpContext context, IServicesRepository repo) =>
        {
            var existing = await repo.GetByIdAsync(id, Owner(context));
            if (existing == null) return Results.NotFound();

            bool targetPublic = request.IsPublic ?? existing.IsPublic;
            bool targetUptime = request.IsUptimeEnabled ?? existing.IsUptimeEnabled;

            if (targetPublic && !targetUptime)
            {
                return Results.BadRequest(new GenericApiResponse(false, "Uptime sağlık takibi aktif olmayan servisler durum sayfasına eklenemez."));
            }

            // UpdateAsync url/health_check_url'i istekteki değerle yazar; tür ve metot boşsa mevcut değer korunur
            if (targetUptime)
            {
                string? checkError = ServiceCheckConfigValidator.Validate(
                    request.CheckType ?? existing.CheckType,
                    request.Url,
                    request.HealthCheckUrl,
                    request.HttpMethod ?? existing.HttpMethod);
                if (checkError != null)
                {
                    return Results.BadRequest(new GenericApiResponse(false, checkError));
                }
            }

            var updated = await repo.UpdateAsync(id, request, Owner(context));
            return updated != null ? Results.Ok(updated) : Results.NotFound();
        }).RequireAdmin();

        group.MapDelete("/{id}", async (string id, HttpContext context, IServicesRepository repo) =>
        {
            bool success = await repo.DeleteAsync(id, Owner(context));
            return success ? Results.Ok(new GenericApiResponse(true, "Servis silindi veya override kaldırıldı.")) : Results.NotFound();
        }).RequireAdmin();

        group.MapPut("/reorder", async (ReorderServicesRequest request, IServicesRepository repo) =>
        {
            if (request.ServiceIds == null || request.ServiceIds.Count == 0)
            {
                return Results.BadRequest(new GenericApiResponse(false, "Sıralanacak servis listesi boş olamaz."));
            }

            await repo.ReorderAsync(request.ServiceIds);
            return Results.Ok(new GenericApiResponse(true, "Servis sıralaması güncellendi."));
        }).RequireAdmin();
    }
}
