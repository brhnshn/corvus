using Corvus.Shared;
using System.Text;
using Corvus.Api.Models;

namespace Corvus.Api.Services;

public interface IComposeFileService
{
    Task<ComposeFileDto> GetComposeFileAsync(string projectName, CancellationToken cancellationToken = default);
    Task<GenericApiResponse> SaveComposeFileAsync(string projectName, SaveComposeFileRequest request, CancellationToken cancellationToken = default);
    Task<ComposeDeployResult> DeployComposeAsync(string projectName, CancellationToken cancellationToken = default, string? expectedRevision = null);
}

public partial class ComposeFileService : IComposeFileService
{
    private readonly IDockerService _dockerService;
    private readonly ILogger<ComposeFileService> _logger;

    private readonly string? _dockerEndpoint;

    public ComposeFileService(IDockerService dockerService, ILogger<ComposeFileService> logger,
        IConfiguration? configuration = null)
    {
        _dockerService = dockerService;
        _logger = logger;
        _dockerEndpoint = Docker.DockerEndpoint.ConfiguredValue(configuration);
    }

    public async Task<ComposeFileDto> GetComposeFileAsync(string projectName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(projectName))
        {
            return new ComposeFileDto
            {
                ProjectName = projectName,
                Exists = false,
                Error = "Proje adı boş olamaz."
            };
        }

        var plan = await ResolvePlanAsync(projectName, cancellationToken);
        var resolvedFilePath = plan?.Files[0];
        if (plan == null || resolvedFilePath == null)
        {
            return new ComposeFileDto
            {
                ProjectName = projectName,
                Exists = false,
                Error = $"'{projectName}' Compose projesine ait geçerli bir compose.yaml veya docker-compose.yml dosyası bulunamadı."
            };
        }

        try
        {
            using var lease = await EnterPlanAsync(plan, cancellationToken);
            if (!File.Exists(resolvedFilePath))
            {
                return new ComposeFileDto
                {
                    ProjectName = projectName,
                    FilePath = resolvedFilePath,
                    Exists = false,
                    Error = $"Compose dosyası diskte bulunamadı: {resolvedFilePath}"
                };
            }

            var revision = plan.Revision();
            string content = await File.ReadAllTextAsync(resolvedFilePath, Encoding.UTF8, cancellationToken);
            var fileInfo = new FileInfo(resolvedFilePath);

            string envPath = plan.Env;
            bool envExists = File.Exists(envPath);
            string? envContent = envExists ? await File.ReadAllTextAsync(envPath, Encoding.UTF8, cancellationToken) : null;

            if (plan.Revision() != revision)
                throw new IOException("Okuma sırasında proje değişti. Yeniden yükleyin.");

            return new ComposeFileDto
            {
                ProjectName = projectName,
                FilePath = plan.Allowed == null ? resolvedFilePath : Path.GetFileName(resolvedFilePath),
                ComposeFiles = plan.Files.Select(path => Path.GetFileName(path)!).ToArray(),
                Revision = revision,
                Content = content,
                EnvContent = envContent,
                EnvFilePath = plan.Allowed == null ? envPath : ".env",
                EnvExists = envExists,
                LastModified = fileInfo.LastWriteTimeUtc,
                Exists = true
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Compose dosyası okunurken hata: {Project} - {Path}",
                Corvus.Api.Utils.SecuritySanitizer.SanitizeLog(projectName),
                Corvus.Api.Utils.SecuritySanitizer.SanitizeLog(resolvedFilePath));
            return new ComposeFileDto
            {
                ProjectName = projectName,
                FilePath = plan.Allowed == null ? resolvedFilePath : "",
                Exists = false,
                Error = plan.Allowed == null ? $"Dosya okuma hatası: {ex.Message}" : "Proje doğrulanamadı."
            };
        }
    }

    public async Task<GenericApiResponse> SaveComposeFileAsync(string projectName, SaveComposeFileRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(projectName))
        {
            return new GenericApiResponse(false, "Proje adı boş olamaz.");
        }

        if (string.IsNullOrWhiteSpace(request.Content))
        {
            return new GenericApiResponse(false, "Compose dosya içeriği boş olamaz.");
        }

        // Sözcüksel (Lexical) doğrulama: YAML içerisinde TAB yasağı kontrolü
        string[] lines = request.Content.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (line.StartsWith('\t') || line.TrimStart().StartsWith('\t'))
            {
                return new GenericApiResponse(false, $"Sözdizimi hatası: Satır {i + 1} sekme karakteri (TAB) içeriyor. YAML standardında girintileme için boşluk (space) kullanılmalıdır.");
            }
        }

        var plan = await ResolvePlanAsync(projectName, cancellationToken);
        var resolvedFilePath = plan?.Files[0];
        if (plan == null || resolvedFilePath == null)
        {
            return new GenericApiResponse(false, $"'{projectName}' projesine ait compose dosyası yolu çözülemedi.");
        }

        try
        {
            using var lease = await EnterPlanAsync(plan, cancellationToken);
            if (plan.Allowed != null && (request.RestartStack ||
                Encoding.UTF8.GetByteCount(request.Content) + (request.EnvContent == null
                    ? (File.Exists(plan.Env) ? new FileInfo(plan.Env).Length : 0)
                    : Encoding.UTF8.GetByteCount(request.EnvContent)) > AllowedComposeProject.MaxBytes))
                return new GenericApiResponse(false, "Compose dosyası isteği geçersiz.");
            if (request.ExpectedRevision != plan.Revision())
                return new GenericApiResponse(false, "Proje değişti. Dosyaları yeniden yükleyin.");
            await ComposeTransaction.SaveAsync(resolvedFilePath, plan.Env, request.Content, request.EnvContent, cancellationToken);
            string revision = plan.Revision();

            // 4. İsteğe bağlı Stack Container'larını yeniden başlatma
            if (request.RestartStack)
            {
                var containers = await _dockerService.GetContainersAsync(cancellationToken);
                var projectContainers = containers.Where(c => 
                    c.Labels != null && 
                    c.Labels.TryGetValue("com.docker.compose.project", out var proj) &&
                    string.Equals(proj, projectName, StringComparison.OrdinalIgnoreCase)
                ).ToList();

                int restartedCount = 0;
                foreach (var container in projectContainers)
                {
                    var res = await _dockerService.RestartContainerAsync(container.Id, cancellationToken);
                    if (res.Success) restartedCount++;
                }

                _dockerService.InvalidateContainersCache();
                return new GenericApiResponse(restartedCount == projectContainers.Count, $"Compose kaydedildi. {restartedCount}/{projectContainers.Count} konteyner yeniden başlatıldı.") { Revision = revision };
            }

            return new GenericApiResponse(true, "Compose dosyası başarıyla kaydedildi (.bak yedeği oluşturuldu).") { Revision = revision };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Compose dosyası kaydedilirken hata oluştu: {Project}", Corvus.Api.Utils.SecuritySanitizer.SanitizeLog(projectName));
            return new GenericApiResponse(false, plan.Allowed == null ? $"Dosya kaydedilemedi: {ex.Message}" : "Dosya kaydedilemedi.");
        }
    }
}
