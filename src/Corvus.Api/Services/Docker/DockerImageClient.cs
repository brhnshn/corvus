using System.Text.Json;
using Corvus.Api.Models;

namespace Corvus.Api.Services.Docker;

public class DockerImageClient
{
    private readonly IDockerHttpTransport _transport;
    private readonly ILogger<DockerHttpClient> _logger;

    public DockerImageClient(IDockerHttpTransport transport, ILogger<DockerHttpClient> logger)
    {
        _transport = transport;
        _logger = logger;
    }

    public async Task<DockerImageInspectInfo?> InspectImageAsync(string imageIdOrName, CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _transport.HttpClient.GetAsync($"/images/{Uri.EscapeDataString(imageIdOrName)}/json", cancellationToken);
            if (!response.IsSuccessStatusCode) return null;

            using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            return await JsonSerializer.DeserializeAsync(stream, CorvusJsonSerializerContext.Default.DockerImageInspectInfo, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Docker imaj inspect alınamadı: {Image}", imageIdOrName);
            return null;
        }
    }

    public async Task<bool> PullImageAsync(string imageName, CancellationToken cancellationToken = default)
    {
        return await PullImageProgressAsync(imageName, null, cancellationToken);
    }

    // Limit each NDJSON record before parsing. A progress log cap alone does not
    // bound the allocation made by ReadLineAsync on a stream with no newline.
    private static async IAsyncEnumerable<string> ReadProgressAsync(StreamReader reader,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        const int maxRecordChars = 64 * 1024;
        var block = new char[4096];
        var record = new System.Text.StringBuilder();
        while (true)
        {
            int count = await reader.ReadAsync(block.AsMemory(), ct);
            if (count == 0) break;
            int offset = 0;
            while (offset < count)
            {
                int end = Array.IndexOf(block, '\n', offset, count - offset);
                int length = (end < 0 ? count : end) - offset;
                if (record.Length + length > maxRecordChars)
                    throw new InvalidDataException("Docker progress record too large.");
                record.Append(block, offset, length);
                if (end < 0) break;
                yield return record.ToString();
                record.Clear();
                offset = end + 1;
            }
        }
        if (record.Length != 0) yield return record.ToString();
    }

    public async Task<bool> PullImageProgressAsync(string imageName, Func<string, Task>? onLogChunk = null, CancellationToken cancellationToken = default)
    {
        try
        {
            using var total = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            total.CancelAfter(TimeSpan.FromMinutes(30));
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(total.Token);
            var timeout = TimeSpan.FromMinutes(2);
            idle.CancelAfter(timeout);
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/images/create?fromImage={Uri.EscapeDataString(imageName)}");
            using var response = await _transport.HttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, idle.Token);
            response.EnsureSuccessStatusCode();
            using var stream = await response.Content.ReadAsStreamAsync(idle.Token);
            using var reader = new StreamReader(stream);
            bool complete = false;
            int remaining = 64 * 1024;
            await foreach (string line in ReadProgressAsync(reader, idle.Token))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                idle.CancelAfter(timeout);
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.TryGetProperty("error", out _) || root.TryGetProperty("errorDetail", out _))
                    throw new InvalidDataException("Docker imaj indirme hatası bildirdi.");

                string status = root.TryGetProperty("status", out var s) ? s.GetString() ?? "" : "";
                string id = root.TryGetProperty("id", out var i) ? i.GetString() ?? "" : "";
                string progress = root.TryGetProperty("progress", out var p) ? p.GetString() ?? "" : "";
                // Docker emits a final image status after all layer progress and digest records.
                complete = id.Length == 0 && (status.StartsWith("Status: Downloaded newer image for ", StringComparison.Ordinal)
                    || status.StartsWith("Status: Image is up to date for ", StringComparison.Ordinal));
                if (onLogChunk != null && remaining > 0 && status.Length > 0)
                {
                    string chunk = (id.Length > 0 ? $"{id}: {status} {progress}".TrimEnd() : status) + "\n";
                    int length = Math.Min(remaining, chunk.Length);
                    await onLogChunk(chunk[..length]).WaitAsync(idle.Token);
                    remaining -= length;
                }
            }
            idle.Token.ThrowIfCancellationRequested();
            return complete;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Docker imaj çekme (pull) başarısız: {Image}", imageName);
            if (onLogChunk != null)
            {
                try { await onLogChunk($"\u001b[31mPull error: {ex.Message}\u001b[0m\n").WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
            }
            return false;
        }
    }

    public async Task<DockerImagesPruneResponse?> PruneImagesAsync(bool all = false, CancellationToken cancellationToken = default)
    {
        try
        {
            string url = $"/images/prune?filters={Uri.EscapeDataString(all ? "{\"dangling\":[\"false\"]}" : "{\"dangling\":[\"true\"]}")}";
            using var response = await _transport.HttpClient.PostAsync(url, null, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Docker images prune API hata döndü: {StatusCode}", response.StatusCode);
                return null;
            }

            using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            return await JsonSerializer.DeserializeAsync(stream, CorvusJsonSerializerContext.Default.DockerImagesPruneResponse, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Docker imajları temizlenemedi.");
            return null;
        }
    }

    public async Task<DockerActionResult> DeleteImageAsync(string imageId, bool force = false, CancellationToken cancellationToken = default)
    {
        try
        {
            string url = $"/images/{Uri.EscapeDataString(imageId)}?force={(force ? "true" : "false")}";
            using var response = await _transport.HttpClient.DeleteAsync(url, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return new DockerActionResult(true, "İmaj silindi.");
            }

            string error = await ExtractErrorMessageAsync(response, "İmaj silinemedi.");
            _logger.LogWarning("Docker imaj silme hatası ({StatusCode}): {ImageId} - {Error}",
                response.StatusCode,
                Corvus.Api.Utils.SecuritySanitizer.SanitizeLog(imageId),
                Corvus.Api.Utils.SecuritySanitizer.SanitizeLog(error));
            return new DockerActionResult(false, error, (int)response.StatusCode);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Docker imaj silinemedi: {ImageId}", Corvus.Api.Utils.SecuritySanitizer.SanitizeLog(imageId));
            return new DockerActionResult(false, $"Docker bağlantı hatası: {ex.Message}", 500);
        }
    }

    public static async Task<string> ExtractErrorMessageAsync(HttpResponseMessage response, string defaultMessage)
    {
        try
        {
            var content = await response.Content.ReadAsStringAsync();
            if (!string.IsNullOrWhiteSpace(content))
            {
                using var doc = JsonDocument.Parse(content);
                if (doc.RootElement.TryGetProperty("message", out var msgProp) && !string.IsNullOrWhiteSpace(msgProp.GetString()))
                {
                    return msgProp.GetString()!;
                }
            }
        }
        catch { }

        return defaultMessage;
    }
}
