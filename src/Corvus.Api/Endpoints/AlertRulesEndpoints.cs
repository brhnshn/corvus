using Corvus.Api.Data;
using Corvus.Api.Models;
using Corvus.Api.Services;

namespace Corvus.Api.Endpoints;

public static class AlertRulesEndpoints
{
    public static void MapAlertRulesEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/alerts/rules")
            .AddEndpointFilter<CorvusAuthFilter>();

        // Kuralları listele
        group.MapGet("/", async (IAlertRuleRepository repo) =>
        {
            var rules = await repo.GetAllRulesAsync();
            return Results.Ok(rules);
        });

        // Tekil kural getir
        group.MapGet("/{id}", async (string id, IAlertRuleRepository repo) =>
        {
            var rule = await repo.GetRuleByIdAsync(id);
            return rule != null ? Results.Ok(rule) : Results.NotFound();
        });

        // Yeni kural oluştur (Admin zorunlu)
        group.MapPost("/", async (CreateAlertRuleRequest req, IAlertRuleRepository repo) =>
        {
            if (string.IsNullOrWhiteSpace(req.Name))
            {
                return Results.BadRequest(new GenericApiResponse(false, "Kural adı boş olamaz."));
            }

            var rule = new AlertRule
            {
                Id = Guid.NewGuid().ToString(),
                Name = req.Name.Trim(),
                TargetType = string.IsNullOrWhiteSpace(req.TargetType) ? "system" : req.TargetType.Trim().ToLowerInvariant(),
                TargetId = req.TargetId?.Trim(),
                Metric = string.IsNullOrWhiteSpace(req.Metric) ? "cpu" : req.Metric.Trim().ToLowerInvariant(),
                Operator = string.IsNullOrWhiteSpace(req.Operator) ? "gt" : req.Operator.Trim().ToLowerInvariant(),
                ThresholdValue = req.ThresholdValue,
                DurationSeconds = req.DurationSeconds > 0 ? req.DurationSeconds : 60,
                CooldownMinutes = req.CooldownMinutes > 0 ? req.CooldownMinutes : 30,
                IsEnabled = req.IsEnabled,
                IsFiring = false,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            if (!rule.IsSupported())
                return Results.BadRequest(new GenericApiResponse(false, "Geçersiz eşik veya desteklenmeyen hedef, metrik ya da işlem."));
            await repo.CreateRuleAsync(rule);
            return Results.Created($"/api/alerts/rules/{rule.Id}", rule);
        }).RequireAdmin();

        // Kural güncelle (Admin zorunlu)
        group.MapPut("/{id}", async (string id, UpdateAlertRuleRequest req, IAlertRuleRepository repo) =>
        {
            var existing = await repo.GetRuleByIdAsync(id);
            if (existing == null)
            {
                return Results.NotFound(new GenericApiResponse(false, "Kural bulunamadı."));
            }

            if (string.IsNullOrWhiteSpace(req.Name))
            {
                return Results.BadRequest(new GenericApiResponse(false, "Kural adı boş olamaz."));
            }

            existing.Name = req.Name.Trim();
            existing.TargetType = string.IsNullOrWhiteSpace(req.TargetType) ? "system" : req.TargetType.Trim().ToLowerInvariant();
            existing.TargetId = req.TargetId?.Trim();
            existing.Metric = string.IsNullOrWhiteSpace(req.Metric) ? "cpu" : req.Metric.Trim().ToLowerInvariant();
            existing.Operator = string.IsNullOrWhiteSpace(req.Operator) ? "gt" : req.Operator.Trim().ToLowerInvariant();
            existing.ThresholdValue = req.ThresholdValue;
            existing.DurationSeconds = req.DurationSeconds > 0 ? req.DurationSeconds : 60;
            existing.CooldownMinutes = req.CooldownMinutes > 0 ? req.CooldownMinutes : 30;
            existing.IsEnabled = req.IsEnabled;
            existing.UpdatedAt = DateTime.UtcNow;

            if (!existing.IsSupported())
                return Results.BadRequest(new GenericApiResponse(false, "Geçersiz eşik veya desteklenmeyen hedef, metrik ya da işlem."));
            existing.IsFiring = false;
            existing.LastTriggeredAt = existing.ViolationStartAt = null;
            await repo.UpdateRuleAsync(existing);
            return Results.Ok(existing);
        }).RequireAdmin();

        // Kural sil (Admin zorunlu)
        group.MapDelete("/{id}", async (string id, IAlertRuleRepository repo) =>
        {
            var existing = await repo.GetRuleByIdAsync(id);
            if (existing == null)
            {
                return Results.NotFound(new GenericApiResponse(false, "Kural bulunamadı."));
            }

            await repo.DeleteRuleAsync(id);
            return Results.Ok(new GenericApiResponse(true, "Kural başarıyla silindi."));
        }).RequireAdmin();
    }
}
