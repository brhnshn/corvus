using Corvus.Api.Models;
using Corvus.Api.Models.Systems;
using Corvus.Api.Services;
using Corvus.Api.Services.Systems;
using Corvus.Api.Services.Docker;
using Corvus.Shared;

namespace Corvus.Api.Endpoints;

public static class ComposeEndpoints
{
    public static void MapComposeEndpoints(this IEndpointRouteBuilder app)
    {
        MapGroup(app.MapGroup("/api/compose"));
        MapGroup(app.MapGroup("/api/v1/compose"));
    }

    private static void MapGroup(RouteGroupBuilder group)
    {
        group.AddEndpointFilter<CorvusAuthFilter>().RequireAdmin();
        group.MapGet("/projects/inventory", InventoryAsync).RequireAdmin();
        group.MapGet("/{projectName}/file", ReadAsync).RequireAdmin();
        group.MapGet("/{projectName}", ReadAsync).RequireAdmin();
        group.MapPut("/{projectName}/file", SaveAsync).RequireAdmin();
        group.MapPut("/{projectName}", SaveAsync).RequireAdmin();
        group.MapPost("/{projectName}/deploy", DeployAsync).RequireAdmin();
    }

    internal static string? Target(HttpRequest request)
    {
        var ids = request.Headers["X-System-Id"].Concat(request.Query["systemId"]).ToArray();
        if (ids.Length == 0) return "local-host"; // Legacy local clients.
        var id = ids[0];
        if (string.IsNullOrWhiteSpace(id) || ids.Any(value => value != id) ||
            id.Length > 128 || id.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_')) return null;
        return id;
    }

    private static IResult Error(int status, string message) =>
        Results.Json(new GenericApiResponse(false, message), CorvusJsonSerializerContext.Default.GenericApiResponse,
            statusCode: status);

    private static IResult Invalid => Error(400, "Compose hedefi veya isteği geçersiz.");

    internal static async Task<IResult> InventoryAsync(HttpContext context,
        IDockerHttpClient docker, ISystemTunnelManager tunnels, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var request = context.Request;
        if (!request.Headers.ContainsKey("X-System-Id") && !request.Query.ContainsKey("systemId")) return Invalid;
        var id = Target(request);
        if (id == null) return Invalid;
        ComposeProjectSummary[] projects;
        if (id == "local-host")
        {
            try
            {
                projects = ComposeFileService.DescribeProjects(await docker.ListContainersAsync(true, ct),
                    hasAdminSession: context.User.IsInRole("admin"));
            }
            catch (Exception ex) when (ex is DockerInventoryException or InvalidDataException)
            {
                return Error(503, "Compose envanteri alınamadı.");
            }
        }
        else
        {
            if (!tunnels.IsConnected(id)) return Error(503, "Uzak ajan çevrimdışı.");
            var rpc = await tunnels.SendDockerRequestAsync(id, new DockerRpcRequest("managed.inventory", HasAdminSession: context.User.IsInRole("admin")),
                TimeSpan.FromSeconds(20)).WaitAsync(ct);
            if (!rpc.Success && (rpc.Message is "unsupported" or "ContainerId is required." or "Docker socket not found on agent host."
                || rpc.Message?.StartsWith("Unknown action:", StringComparison.Ordinal) == true))
                return Error(501, "Ajan bu envanteri desteklemiyor.");
            if (!rpc.Success || rpc.Projects is not { Length: <= ComposeDefinition.MaxProjects } rows ||
                rows.Any(p => p == null || !ComposeDefinition.ValidName(p.Name) || p.Containers <= 0 ||
                    p.Status is not ("recognized" or "external" or "multiple_files" or "inconsistent" or
                        "unavailable" or "missing_metadata" or "unsupported")) ||
                rows.DistinctBy(p => p.Name, StringComparer.Ordinal).Count() != rows.Length)
                return Error(502, "Uzak Compose envanteri doğrulanamadı.");
            projects = rows;
        }
        return Results.Json(new ComposeInventoryDto(id, projects), CorvusJsonSerializerContext.Default.ComposeInventoryDto);
    }

    private static async Task<IResult> ReadAsync(string projectName, HttpContext context,
        IComposeFileService composeService, ISystemTunnelManager tunnels, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var id = Target(context.Request);
        if (id == null) return Invalid;
        var hasAdminSession = context.User.IsInRole("admin");
        if (id == "local-host" && ComposeProjectPolicy.Current.Configured && !hasAdminSession)
            return Error(403, "Yönetici oturumu gerekiyor.");
        if (id == "local-host")
            return Results.Json(await composeService.GetComposeFileAsync(projectName, ct),
                CorvusJsonSerializerContext.Default.ComposeFileDto);
        return await RemoteAsync(tunnels, id, projectName, "managed.read", null, null, hasAdminSession);
    }

    private static async Task<IResult> SaveAsync(string projectName, SaveComposeFileRequest request,
        HttpContext context, IComposeFileService composeService, ISystemTunnelManager tunnels, CancellationToken ct)
    {
        var id = Target(context.Request);
        if (id == null) return Invalid;
        var hasAdminSession = context.User.IsInRole("admin");
        if (id == "local-host" && ComposeProjectPolicy.Current.Configured && !hasAdminSession)
            return Error(403, "Yönetici oturumu gerekiyor.");
        if (id != "local-host")
            return await RemoteAsync(tunnels, id, projectName, "managed.save", request.ExpectedRevision, request, hasAdminSession);
        var result = await composeService.SaveComposeFileAsync(projectName, request, ct);
        return Results.Json(result, CorvusJsonSerializerContext.Default.GenericApiResponse, statusCode: result.Success ? 200 : 400);
    }

    private static async Task<IResult> DeployAsync(string projectName, HttpContext context,
        IComposeFileService composeService, ISystemTunnelManager tunnels, CancellationToken ct)
    {
        var id = Target(context.Request);
        if (id == null) return Invalid;
        var hasAdminSession = context.User.IsInRole("admin");
        if (id == "local-host" && ComposeProjectPolicy.Current.Configured && !hasAdminSession)
            return Error(403, "Yönetici oturumu gerekiyor.");
        var revision = context.Request.Headers.IfMatch.ToString().Trim('"');
        if (id != "local-host")
            return await RemoteAsync(tunnels, id, projectName, "managed.up", revision, null, hasAdminSession);
        var result = await composeService.DeployComposeAsync(projectName, ct, revision);
        return Results.Json(result, CorvusJsonSerializerContext.Default.ComposeDeployResult, statusCode: result.Success ? 200 : 400);
    }

    internal static async Task<IResult> RemoteAsync(ISystemTunnelManager tunnels, string id, string project,
        string action, string? revision, SaveComposeFileRequest? save, bool hasAdminSession = false)
    {
        if (project.Length is 0 or > 128 || !char.IsAsciiLetterOrDigit(project[0])
            || project.Any(c => !(char.IsAsciiDigit(c) || char.IsAsciiLetterLower(c) || c is '-' or '_')))
            return Invalid;
        if (save != null && (save.RestartStack || string.IsNullOrWhiteSpace(save.Content)
            || save.Content.Length + (long)(save.EnvContent?.Length ?? 0) > 128 * 1024)) return Invalid;
        var prefix = id + ":";
        if (action != "managed.read")
        {
            if (string.IsNullOrEmpty(revision)) return Invalid;
            if (!revision.StartsWith(prefix, StringComparison.Ordinal) || revision.Length != prefix.Length + 64)
                return Error(409, "Hedef veya sürüm değişti. Dosyayı yeniden yükleyin.");
            revision = revision[prefix.Length..];
        }
        if (!tunnels.IsConnected(id)) return Error(503, "Uzak ajan çevrimdışı.");
        var req = new DockerRpcRequest(action, ProjectName: project, FileContent: save?.Content,
            EnvContent: save?.EnvContent, ComposeRevision: revision, HasAdminSession: hasAdminSession);
        var rpc = await tunnels.SendDockerRequestAsync(id, req,
            action == "managed.up" ? TimeSpan.FromMinutes(10) : TimeSpan.FromSeconds(20));
        if (!rpc.Success)
        {
            return rpc.Message switch
            {
                "revision" or "reload" => Error(409, "Dosya değişti. Yeniden yükleyin."),
                "invalid" => Invalid,
                "admin_required" => Error(403, "Yönetici oturumu gerekiyor."),
                "unmanaged" or "unavailable" => Error(409, "Ajan proje izinlerini, etiketlerini veya dosyalarını doğrulayamadı."),
                "unsupported" => Error(501, "Ajanı güncelleyin."),
                _ when rpc.Message?.StartsWith("Unknown action:", StringComparison.Ordinal) == true ||
                    rpc.Message is "ContainerId is required." or "Docker socket not found on agent host."
                    => Error(501, "Ajan bu Compose işlemini desteklemiyor. Ajanı güncelleyin."),
                _ => Error(502, "Uzak Compose işlemi doğrulanamadı. Yeniden denemeden önce durumu kontrol edin.")
            };
        }
        if (action == "managed.up")
            return Results.Json(new ComposeDeployResult { Success = true, Output = rpc.Message ?? "" },
                CorvusJsonSerializerContext.Default.ComposeDeployResult);
        if (rpc.ComposeRevision is not { Length: 64 } hash || !hash.All(char.IsAsciiHexDigit))
            return Error(502, "Ajan sürüm döndürmedi.");
        if (action == "managed.save")
            return Results.Json(new GenericApiResponse(true, null) { Revision = prefix + hash },
                CorvusJsonSerializerContext.Default.GenericApiResponse);
        if (rpc.FileContent == null) return Error(502, "Compose dosyası alınamadı.");
        var files = rpc.ComposeFiles;
        if (files != null && (files.Length is 0 or > 16 || files.Any(file => !ComposeProjectPolicy.ValidFile(file)) ||
            files.Distinct(StringComparer.Ordinal).Count() != files.Length))
            return Error(502, "Ajanın dosya listesi doğrulanamadı.");
        return Results.Json(new ComposeFileDto
        {
            ProjectName = project, FilePath = files?[0] ?? $"stacks/{project}/compose.yaml",
            ComposeFiles = files, EnvFilePath = files == null ? $"stacks/{project}/.env" : ".env",
            Content = rpc.FileContent, EnvContent = rpc.EnvContent, EnvExists = rpc.EnvContent != null,
            Revision = prefix + hash, Exists = true
        }, CorvusJsonSerializerContext.Default.ComposeFileDto);
    }
}
