using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Corvus.Api.Models;
using Corvus.Api.Models.Deployments;

namespace Corvus.Api.Services.Deployments;

public partial class DeploymentEngine
{
    public async Task<DeploymentRecord> StartScratchDeploymentAsync(
        ScratchDeploymentRequest request,
        string triggeredBy = "user",
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Image))
        {
            throw new ArgumentException("İmaj adı zorunludur.", nameof(request.Image));
        }

        if (string.IsNullOrWhiteSpace(request.ContainerName))
        {
            throw new ArgumentException("Konteyner adı zorunludur.", nameof(request.ContainerName));
        }

        string containerName = request.ContainerName.Trim().TrimStart('/');
        string imageName = request.Image.Trim();

        // 0. Corvus Öz-Koruma Kuralı (Self-Preservation Guard)
        if (containerName.Contains("corvus", StringComparison.OrdinalIgnoreCase) ||
            imageName.Contains("corvus", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Corvus adı veya imajı içeren konteynerler panel üzerinden dağıtılamaz (Corvus Self-Preservation Guard).");
        }

        // 1. Kilit kontrolü (containerName bazında)
        if (!_lockManager.TryAcquireLock($"name:{containerName}", out var lockReleaser))
        {
            throw new InvalidOperationException($"Bu konteyner ismi ({containerName}) için şu anda aktif bir dağıtım yürütülüyor.");
        }

        try
        {
            var existing = await _dockerClient.InspectContainerAsync(containerName, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (existing != null)
                throw new InvalidOperationException($"'{containerName}' adında bir konteyner zaten mevcut.");

            var record = new DeploymentRecord
            {
                Id = $"dep_scratch_{Guid.NewGuid():N}",
                TargetType = "container",
                TargetId = containerName,
                TargetName = containerName,
                TriggerType = "manual_scratch",
                TriggeredBy = triggeredBy,
                Status = "pending",
                CurrentStep = "queued",
                ImageName = imageName,
                CreatedAt = DateTime.UtcNow.ToString("o")
            };
            await QueueAsync(record, () => ExecuteScratchPipelineAsync(record, request), lockReleaser);
            return record;
        }
        catch
        {
            lockReleaser.Dispose();
            throw;
        }
    }
}
