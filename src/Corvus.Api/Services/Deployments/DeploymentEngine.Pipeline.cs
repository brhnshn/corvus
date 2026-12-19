using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Corvus.Api.Models;
using Corvus.Api.Models.Deployments;

namespace Corvus.Api.Services.Deployments;

public partial class DeploymentEngine
{
    private async Task ExecutePipelineAsync(DeploymentRecord record, DockerContainerInspectInfo inspect, bool pullLatest)
    {
        var stopwatch = Stopwatch.StartNew();
        var logBuffer = new StringBuilder();
        string containerId = record.TargetId;
        string originalName = record.TargetName;
        string imageName = record.ImageName;

        void AppendLog(string chunk)
        {
            const int logLimit = 256 * 1024;
            if (logBuffer.Length >= logLimit) return;
            if (chunk.Length > logLimit - logBuffer.Length)
                chunk = chunk[..(logLimit - logBuffer.Length)];
            logBuffer.Append(chunk);
            var payload = JsonSerializer.Serialize(new DeploymentLogChunkEventPayload(
                "log",
                record.Id,
                chunk,
                DateTime.UtcNow.ToString("o")
            ), CorvusJsonSerializerContext.Default.DeploymentLogChunkEventPayload);

            DispatchStreamMessage(record.Id, new DeploymentStreamMessage("log", payload));
        }

        async Task ChangeStepAsync(string step)
        {
            record.CurrentStep = step;
            await _deploymentRepo.UpdateStepAsync(record.Id, step);

            var payload = JsonSerializer.Serialize(new DeploymentStepChangedEventPayload(
                "step_changed",
                record.Id,
                step,
                DateTime.UtcNow.ToString("o")
            ), CorvusJsonSerializerContext.Default.DeploymentStepChangedEventPayload);

            DispatchStreamMessage(record.Id, new DeploymentStreamMessage("step_changed", payload));
            DispatchGlobalEvent("deployment_step_changed", payload);
        }

        AppendLog($"\u001b[36m[Corvus Engine] Dağıtım başlatıldı: {originalName} (ID: {record.Id})\u001b[0m\n");
        AppendLog($"Hedef İmaj: {imageName} | Tetikleyici: {record.TriggerType} ({record.TriggeredBy})\n\n");

        var swap = new ContainerReplacement(_dockerClient, inspect);

        try
        {
            // Adım 1: Pre-pull (Fail-Fast Kapısı)
            if (pullLatest)
            {
                await ChangeStepAsync("pulling");
                AppendLog($"\u001b[33m--- Adım 1/4: Güncel imaj çekiliyor ({imageName}) ---\u001b[0m\n");

                bool pullSuccess = await _dockerClient.PullImageProgressAsync(imageName, chunk =>
                {
                    AppendLog(chunk);
                    return Task.CompletedTask;
                });

                if (!pullSuccess)
                {
                    throw new InvalidOperationException($"Pre-pull fail-fast: '{imageName}' imajı çekilemedi veya erişilemedi. Çalışan konteynere dokunulmadı.");
                }

                AppendLog($"\u001b[32m✔ İmaj başarıyla çekildi.\u001b[0m\n\n");
            }

            // Yeni imaj inspect
            var newImgInspect = await _dockerClient.InspectImageAsync(imageName);
            if (string.IsNullOrWhiteSpace(newImgInspect?.Id))
                throw new InvalidOperationException("İmaj kimliği doğrulanamadı.");
            string newDigest = newImgInspect.Id;
            record.NewDigest = newDigest;
            AppendLog($"Yeni İmaj ID: {newDigest}\n");

            // Adım 2: Konteyner Yeniden Oluşturma (Recreating)
            await ChangeStepAsync("recreating");
            AppendLog($"\u001b[33m--- Adım 2/4: Konteyner yeniden yapılandırılıyor ---\u001b[0m\n");

            var journal = _deploymentRepo as Corvus.Api.Data.IDeploymentJournal;
            if (journal != null) await journal.CheckpointAsync(record.Id, inspect.State?.Running == true, null, newDigest);
            await swap.ReplaceAsync(imageName, newImgInspect.Id, async () =>
            {
                if (journal != null) await journal.CheckpointAsync(record.Id, inspect.State?.Running == true, swap.NewId, newDigest);
                await ChangeStepAsync("healthcheck");
            }, record.Id);
            AppendLog($"Devir doğrulandı ({swap.NewId}).\n");

            // Adım 4: Canlı (Live / Success)
            stopwatch.Stop();
            long durationMs = stopwatch.ElapsedMilliseconds;
            // Check before publishing live, then recheck after the asynchronous step write.
            await swap.VerifyHandoffAsync();
            await ChangeStepAsync("live");
            await swap.VerifyHandoffAsync();
            AppendLog($"\u001b[32m--- Adım 4/4: Dağıtım başarıyla tamamlandı! (Süre: {durationMs} ms) ---\u001b[0m\n");

            record.Status = "success";
            record.DurationMs = durationMs;
            record.LogOutput = logBuffer.ToString();
            record.CompletedAt = DateTime.UtcNow.ToString("o");

            await _deploymentRepo.CompleteAsync(record.Id, "success", newDigest, durationMs, null, record.LogOutput);

            // A committed replacement survives cleanup errors.
            try
            {
                await swap.RetireBackupAsync();
            }
            catch (Exception cleanup)
            {
                _logger.LogWarning(cleanup, "Yedek temizlenemedi: {Id}", containerId);
                AppendLog($"Yedek korunuyor: {containerId}\n");
            }

            var compPayload = JsonSerializer.Serialize(new DeploymentCompletedEventPayload(
                "completed",
                record.Id,
                "success",
                durationMs,
                newDigest,
                null,
                DateTime.UtcNow.ToString("o")
            ), CorvusJsonSerializerContext.Default.DeploymentCompletedEventPayload);

            DispatchStreamMessage(record.Id, new DeploymentStreamMessage("completed", compPayload));
            DispatchGlobalEvent("deployment_completed", compPayload);

        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            long durationMs = stopwatch.ElapsedMilliseconds;
            _logger.LogError(ex, "Dağıtım sırasında hata meydana geldi: {DeploymentId} - {Message}", record.Id, ex.Message);

            AppendLog($"\n\u001b[31m[HATA] {ex.Message}\u001b[0m\n");

            // ROLLBACK MEKANİZMASI
            bool isRolledBack = false;
            try
            {
                isRolledBack = await swap.RestoreAsync();
                if (isRolledBack) AppendLog("Rollback başarılı. Eski konteyner geri yüklendi.\n");
                else if (swap.Ready) AppendLog($"Otomatik geri alma yapılmadı. {swap.NewId} ve {containerId} kimliklerini doğrulayın.\n");
            }
            catch (Exception rollback)
            {
                AppendLog($"Geri alma doğrulanamadı: {rollback.Message}\n");
                _logger.LogError(rollback, "Geri alma başarısız: {Id}", record.Id);
            }

            string finalStatus = isRolledBack ? "rolled_back" : "failed";
            record.Status = finalStatus;
            record.CurrentStep = finalStatus;
            record.DurationMs = durationMs;
            record.ErrorMessage = ex.Message;
            record.LogOutput = logBuffer.ToString();
            record.CompletedAt = DateTime.UtcNow.ToString("o");

            await _deploymentRepo.CompleteAsync(record.Id, finalStatus, record.NewDigest, durationMs, ex.Message, record.LogOutput);

            var failPayload = JsonSerializer.Serialize(new DeploymentCompletedEventPayload(
                "completed",
                record.Id,
                finalStatus,
                durationMs,
                record.NewDigest,
                ex.Message,
                DateTime.UtcNow.ToString("o")
            ), CorvusJsonSerializerContext.Default.DeploymentCompletedEventPayload);

            DispatchStreamMessage(record.Id, new DeploymentStreamMessage("completed", failPayload));
            DispatchGlobalEvent("deployment_failed", failPayload);

        }
        finally
        {
            // İstemci kanallarını nazikçe kapat ve sözlükten temizle
            if (_streamSubscribers.TryRemove(record.Id, out var subs))
            {
                foreach (var channel in subs.Values)
                {
                    channel.Writer.TryComplete();
                }
            }

        }
    }
}
