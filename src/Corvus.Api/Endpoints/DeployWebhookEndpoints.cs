using Corvus.Api.Data;
using Corvus.Api.Models;
using Corvus.Api.Services;

namespace Corvus.Api.Endpoints;

public static class DeployWebhookEndpoints
{
    public static void MapDeployWebhookEndpoints(this IEndpointRouteBuilder app)
    {
        // Yetkilendirme CorvusAuthFilter yerine URL token üzerinden yapılır (Inbound Webhook standardı)
        app.MapPost("/api/hooks/deploy/{token}", async (
            string token,
            DeployWebhookRequest? request,
            HttpContext context,
            IDockerService docker,
            Corvus.Api.Services.Deployments.IDeploymentEngine deploymentEngine,
            IDeploymentRepository deploymentRepo,
            Corvus.Api.Services.Deployments.IDeployWebhookTokenValidator tokenValidator,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            var logger = loggerFactory.CreateLogger("DeployWebhookEndpoints");

            string clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            var tokenCheck = await tokenValidator.ValidateAsync(token, clientIp);
            if (!tokenCheck.IsValid)
            {
                return Results.Json(new DeployWebhookResult { Success = false, Message = tokenCheck.ErrorMessage ?? string.Empty },
                    CorvusJsonSerializerContext.Default.DeployWebhookResult, statusCode: tokenCheck.StatusCode);
            }

            // Dağıtım / Güncelleme Tetikleme
            bool pullLatest = request?.PullLatest ?? true;
            string? targetContainerId = request?.ContainerId ?? context.Request.Query["containerId"].ToString();
            string? targetProject = request?.ProjectName ?? context.Request.Query["projectName"].ToString();
            bool waitSync = false;
            if (context.Request.Query.TryGetValue("wait", out var waitVal) &&
                (string.Equals(waitVal, "true", StringComparison.OrdinalIgnoreCase) || waitVal == "1"))
            {
                waitSync = true;
            }

            List<string> targets;
            var unavailable = new List<string>();
            if (!string.IsNullOrWhiteSpace(targetContainerId))
                targets = [targetContainerId];
            else if (!string.IsNullOrWhiteSpace(targetProject))
            {
                var all = await docker.GetContainersAsync(ct);
                targets = all.Where(c => c.Labels?.TryGetValue("com.docker.compose.project", out var project) == true
                        && string.Equals(project, targetProject, StringComparison.OrdinalIgnoreCase))
                    .Select(c => c.Id).ToList();
                if (targets.Count == 0)
                    return Results.Json(new DeployWebhookResult { Message = "Compose projesi bulunamadı." },
                        CorvusJsonSerializerContext.Default.DeployWebhookResult, statusCode: 404);
            }
            else
            {
                var updates = await docker.CheckAllContainersUpdateAsync(ct);
                targets = updates.Where(u => u.HasUpdate && string.IsNullOrEmpty(u.Error)).Select(u => u.ContainerId).ToList();
                unavailable = updates.Where(u => !string.IsNullOrEmpty(u.Error)).Select(u => u.ContainerId).ToList();
            }

            var result = await DeployTargetsAsync(targets, unavailable, waitSync, pullLatest, deploymentEngine, deploymentRepo, logger, ct);
            var code = result.Success ? (result.Outcomes.ContainsValue("accepted") ? 202 : 200)
                : result.Outcomes.ContainsValue("timeout") ? 504 : 500;
            return Results.Json(result, CorvusJsonSerializerContext.Default.DeployWebhookResult, statusCode: code);
        });
    }

    public static async Task<DeployWebhookResult> DeployTargetsAsync(
        IEnumerable<string> targets, IEnumerable<string> unavailable, bool waitSync, bool pullLatest,
        Services.Deployments.IDeploymentEngine engine, IDeploymentRepository repository, ILogger logger, CancellationToken ct)
    {
        var result = new DeployWebhookResult();
        foreach (var id in unavailable) result.Outcomes[id] = "check_failed";
        foreach (var target in targets.Distinct(StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var job = await engine.StartDeploymentAsync(target, "webhook_github", "github_actions", pullLatest, ct);
                result.DeploymentIds[target] = job.Id;
                if (!waitSync)
                {
                    result.Outcomes[target] = "accepted";
                    continue;
                }
                await engine.WaitForCompletionAsync(job.Id, TimeSpan.FromSeconds(120), ct);
                var final = await repository.GetByIdAsync(job.Id);
                result.Outcomes[target] = final?.Status switch
                {
                    "success" => "success",
                    "failed" => "failed",
                    "rolled_back" => "rolled_back",
                    _ => "unknown"
                };
                if (final?.Status == "success") result.RestartedContainers.Add(target);
            }
            catch (TimeoutException)
            {
                result.Outcomes[target] = "timeout";
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Webhook dağıtımı doğrulanamadı: {ContainerId}", target);
                result.Outcomes[target] = result.DeploymentIds.ContainsKey(target) ? "unknown" : "rejected";
            }
        }
        var failed = result.Outcomes.Values.Count(x => x is not ("success" or "accepted"));
        result.Success = failed == 0;
        result.Message = failed > 0 ? $"{failed} hedef için dağıtım veya güncelleme denetimi doğrulanamadı."
            : result.Outcomes.Count == 0 ? "Güncellenecek konteyner bulunamadı."
            : waitSync ? $"{result.RestartedContainers.Count} hedef doğrulandı."
            : $"{result.DeploymentIds.Count} dağıtım kabul edildi.";
        return result;
    }
}
