using Corvus.Api.Models;

namespace Corvus.Api.Services;

internal static class SetupGate
{
    internal static HostFeature Required(HttpContext context)
    {
        var request = context.Request;
        // Match server-owned templates rather than user-supplied URLs or container names.
        string path = ((context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "").TrimEnd('/').ToLowerInvariant();
        bool write = !HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method);
        if (path.StartsWith("/api/v1/systems/{id}/",StringComparison.Ordinal))
        {
            if (request.RouteValues["id"] is string target && Remote(target)) return HostFeature.None;
            if (path.Contains("/systemd") || path.EndsWith("/tools/control", StringComparison.Ordinal)) return HostFeature.Systemd;
            if (path.EndsWith("/files",StringComparison.Ordinal)) return HostFeature.Files;
            if (path.Contains("/shell")) return HostFeature.Terminal;
            if (write && (path.Contains("/automations") || path.Contains("/docker/") ||
                path.Contains("/containers/"))) return HostFeature.Docker;
        }
        if (path.StartsWith("/api/v1/systems/systemd",StringComparison.Ordinal)) return HostFeature.Systemd;
        bool compose = path.StartsWith("/api/v1/compose/", StringComparison.Ordinal) ||
            path.StartsWith("/api/compose/", StringComparison.Ordinal);
        if (compose ||
            path.StartsWith("/api/v1/containers/",StringComparison.Ordinal) ||
            path.StartsWith("/api/containers/",StringComparison.Ordinal))
        {
            // Both Compose groups expose a shorthand GET without the /file suffix.
            if (!write && !path.EndsWith("/terminal", StringComparison.Ordinal) &&
                !(compose && path.Contains("/{projectname}", StringComparison.Ordinal))) return HostFeature.None;
            bool routed = compose ||
                path is "/api/containers/{id}" or "/api/containers/{id}/start" or "/api/containers/{id}/stop"
                    or "/api/containers/{id}/restart" or "/api/containers/{id}/pause" or "/api/containers/{id}/unpause"
                    or "/api/containers/{id}/terminal" or "/api/containers/{id}/resources"
                    or "/api/containers/{id}/update-config";
            if (routed && Remote(Endpoints.ComposeEndpoints.Target(request))) return HostFeature.None;
            return HostFeature.Docker;
        }
        if (path.StartsWith("/api/hooks/deploy/",StringComparison.Ordinal) ||
            (write && path.StartsWith("/api/deployments",StringComparison.Ordinal))) return HostFeature.Docker;
        return HostFeature.None;
    }

    internal static bool Remote(string? id) => !string.IsNullOrWhiteSpace(id) &&
        !id.Trim().Equals("local-host",StringComparison.OrdinalIgnoreCase) &&
        !id.Trim().Equals("local",StringComparison.OrdinalIgnoreCase);

    internal static async Task Invoke(HttpContext context, RequestDelegate next)
    {
        var req = context.Request;
        if (!req.Path.StartsWithSegments("/api") && !req.Path.StartsWithSegments("/mcp"))
        {
            await next(context);
            return;
        }
        var access = context.RequestServices.GetRequiredService<SetupAccess>();
        if (access.Status.NeedsClaim)
        {
            var path = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
            if (path is "/api/setup/status" or "/api/setup/claim" or "/api/auth/status" or "/api/ready")
            {
                await next(context);
                return;
            }
            context.Response.StatusCode = 403;
            return;
        }
        if (!access.Allowed(Required(context),out var stop))
        {
            context.Response.StatusCode = 403;
            return;
        }
        if (!stop.CanBeCanceled) { await next(context); return; }
        var original = context.RequestAborted;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(original,stop);
        context.RequestAborted = lifetime.Token;
        try { await next(context); }
        finally { context.RequestAborted = original; }
    }
}
