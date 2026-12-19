using System.Collections.Concurrent;
using Corvus.Api.Models;

namespace Corvus.Api.Services;

public partial class DockerService
{
    public async Task<DockerActionResult> UpdateContainerAsync(string containerId, DockerContainerUpdateRequest request, CancellationToken cancellationToken = default)
    {
        var result = await _client.UpdateContainerAsync(containerId, request, cancellationToken);
        if (result.Success)
        {
            InvalidateContainersCache();
        }
        return result;
    }

    public async Task<DockerActionResult> UpdateContainerConfigAsync(string containerId, ContainerResourceUpdateRequest request, CancellationToken cancellationToken = default)
    {
        var result = await _client.UpdateContainerConfigAsync(containerId, request, cancellationToken);
        if (result.Success)
        {
            _statsCache.TryRemove(containerId, out _);
            InvalidateContainersCache();
        }
        return result;
    }

    public static List<string> ExtractTagsFromLabels(Dictionary<string, string>? labels)
    {
        var tags = new List<string>();
        if (labels == null) return tags;

        if (labels.TryGetValue("corvus.tags", out var lTags) && !string.IsNullOrWhiteSpace(lTags))
        {
            tags.AddRange(lTags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }
        if (labels.TryGetValue("environment", out var envTag) && !string.IsNullOrWhiteSpace(envTag))
        {
            tags.Add(envTag.Trim());
        }
        else if (labels.TryGetValue("env", out var shortEnvTag) && !string.IsNullOrWhiteSpace(shortEnvTag))
        {
            tags.Add(shortEnvTag.Trim());
        }
        if (labels.TryGetValue("com.docker.compose.project", out var cProj) && !string.IsNullOrWhiteSpace(cProj))
        {
            tags.Add(cProj.Trim());
        }
        return tags.Where(t => !string.IsNullOrWhiteSpace(t))
                   .Distinct(StringComparer.OrdinalIgnoreCase)
                   .ToList();
    }

    public async Task<ContainerImageUpdateInfo> CheckContainerUpdateAsync(string containerId, CancellationToken cancellationToken = default)
    {
        var inspect = await InspectContainerAsync(containerId, cancellationToken);
        if (inspect == null)
        {
            return new ContainerImageUpdateInfo
            {
                ContainerId = containerId,
                Error = "Konteyner bulunamadı veya inspect verisi alınamadı."
            };
        }

        string imageName = inspect.Config?.Image ?? inspect.Image ?? string.Empty;
        if (string.IsNullOrWhiteSpace(imageName))
        {
            return new ContainerImageUpdateInfo
            {
                ContainerId = containerId,
                Error = "Konteyner imaj adı okunamadı."
            };
        }

        List<string>? repoDigests = null;
        if (!string.IsNullOrEmpty(inspect.Image))
        {
            var imageInspect = await _client.InspectImageAsync(inspect.Image, cancellationToken);
            repoDigests = imageInspect?.RepoDigests;
        }

        if (_ociRegistryClient == null)
        {
            return new ContainerImageUpdateInfo
            {
                ContainerId = containerId,
                Image = imageName,
                Error = "OCI registry servisi yapılandırılmamış."
            };
        }

        return await _ociRegistryClient.CheckContainerUpdateAsync(containerId, imageName, inspect.Image, repoDigests, cancellationToken);
    }

    public async Task<List<ContainerImageUpdateInfo>> CheckAllContainersUpdateAsync(CancellationToken cancellationToken = default)
    {
        var containers = await GetContainersAsync(cancellationToken);
        var results = new List<ContainerImageUpdateInfo>();

        foreach (var c in containers)
        {
            if (ShouldIgnoreContainer(c)) continue;
            var updateInfo = await CheckContainerUpdateAsync(c.Id, cancellationToken);
            results.Add(updateInfo);
        }

        return results;
    }

    public async Task<DockerActionResult> RecreateContainerAsync(string containerId, bool pullLatest = true, CancellationToken cancellationToken = default)
    {
        if (_deploymentEngine == null)
            return new DockerActionResult(false, "Dağıtım motoru kullanılabilir değil.", 503);
        try
        {
            var job = await _deploymentEngine.StartDeploymentAsync(containerId, "manual_ui", "user", pullLatest, cancellationToken);
            await _deploymentEngine.WaitForCompletionAsync(job.Id, TimeSpan.FromMinutes(15), cancellationToken);
            return job.Status switch
            {
                "success" => new DockerActionResult(true, $"Konteyner '{job.TargetName}' yeniden oluşturuldu."),
                "rolled_back" => new DockerActionResult(false, $"Eski konteyner geri yüklendi. {job.ErrorMessage}", 500),
                _ => new DockerActionResult(false, job.ErrorMessage ?? "Dağıtım doğrulanamadı.", 500)
            };
        }
        catch (KeyNotFoundException ex) { return new DockerActionResult(false, ex.Message, 404); }
        catch (InvalidOperationException ex) { return new DockerActionResult(false, ex.Message, 409); }
        catch (TimeoutException) { return new DockerActionResult(false, "Bekleme süresi aşıldı. Dağıtım devam edebilir.", 504); }
        finally { InvalidateContainersCache(); }
    }
}
