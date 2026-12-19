using System.Net.Http.Headers;
using System.Text.Json;
using Corvus.Api.Models;

namespace Corvus.Api.Services;

public record ParsedImageReference(
    string Registry,
    string Repository,
    string Tag,
    string FullReference
);

public interface IOciRegistryClient
{
    ParsedImageReference ParseImage(string image);
    Task<string?> GetRemoteDigestAsync(string image, CancellationToken cancellationToken = default);
    Task<ContainerImageUpdateInfo> CheckContainerUpdateAsync(
        string containerId, 
        string imageName, 
        string? localImageId, 
        List<string>? repoDigests, 
        CancellationToken cancellationToken = default);
}

public partial class OciRegistryClient : IOciRegistryClient
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<OciRegistryClient> _logger;

    public OciRegistryClient(HttpClient httpClient, ILogger<OciRegistryClient> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
        _httpClient.Timeout = TimeSpan.FromSeconds(10);
    }

    public ParsedImageReference ParseImage(string image)
    {
        if (string.IsNullOrWhiteSpace(image))
        {
            return new ParsedImageReference("registry-1.docker.io", "library/unknown", "latest", image);
        }

        string clean = image.Trim();
        // sha256 digest eki varsa kaldır (örn: nginx@sha256:...)
        int atIdx = clean.IndexOf('@');
        if (atIdx >= 0)
        {
            clean = clean[..atIdx];
        }

        string tag = "latest";
        int lastColon = clean.LastIndexOf(':');
        int lastSlash = clean.LastIndexOf('/');

        // Tag ayrımı (colon slash'tan sonraysa tag'dir)
        if (lastColon > lastSlash)
        {
            tag = clean[(lastColon + 1)..];
            clean = clean[..lastColon];
        }

        string registry;
        string repository;

        string[] parts = clean.Split('/');
        if (parts.Length == 1)
        {
            // Örn: "nginx" -> Docker Hub resmi kütüphanesi
            registry = "registry-1.docker.io";
            repository = $"library/{parts[0]}";
        }
        else if (parts[0] != "localhost" && !parts[0].Contains('.') && !parts[0].Contains(':'))
        {
            // Örn: "portainer/portainer-ce" -> Docker Hub kullanıcı deposu
            registry = "registry-1.docker.io";
            repository = clean;
        }
        else
        {
            // Host içerenler: ghcr.io, quay.io, docker.io veya özel registry
            registry = parts[0];
            repository = string.Join('/', parts.Skip(1));

            if (registry is "docker.io" or "index.docker.io" or "registry-1.docker.io")
            {
                registry = "registry-1.docker.io";
                if (!repository.Contains('/'))
                {
                    repository = $"library/{repository}";
                }
            }
        }

        return new ParsedImageReference(registry, repository, tag, image);
    }

    public async Task<string?> GetRemoteDigestAsync(string image, CancellationToken cancellationToken = default)
    {
        var parsed = ParseImage(image);
        try
        {
            string? token = await AcquireBearerTokenAsync(parsed, cancellationToken);

            string manifestUrl = $"https://{parsed.Registry}/v2/{parsed.Repository}/manifests/{parsed.Tag}";
            using var req = new HttpRequestMessage(HttpMethod.Head, manifestUrl);

            // OCI ve Docker v2 manifest kabul header'ları
            req.Headers.TryAddWithoutValidation("Accept", 
                "application/vnd.docker.distribution.manifest.v2+json, " +
                "application/vnd.docker.distribution.manifest.list.v2+json, " +
                "application/vnd.oci.image.manifest.v1+json, " +
                "application/vnd.oci.image.index.v1+json");

            if (!string.IsNullOrEmpty(token))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            using var resp = await _httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            // 401 Unauthorized durumunda www-authenticate challenge üzerinden tekrar dene
            if (resp.StatusCode == System.Net.HttpStatusCode.Unauthorized && string.IsNullOrEmpty(token))
            {
                string? challengeToken = await HandleAuthChallengeAsync(resp.Headers.WwwAuthenticate, parsed, cancellationToken);
                if (!string.IsNullOrEmpty(challengeToken))
                {
                    using var retryReq = new HttpRequestMessage(HttpMethod.Head, manifestUrl);
                    retryReq.Headers.TryAddWithoutValidation("Accept", 
                        "application/vnd.docker.distribution.manifest.v2+json, " +
                        "application/vnd.docker.distribution.manifest.list.v2+json, " +
                        "application/vnd.oci.image.manifest.v1+json, " +
                        "application/vnd.oci.image.index.v1+json");
                    retryReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", challengeToken);

                    using var retryResp = await _httpClient.SendAsync(retryReq, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                    if (retryResp.IsSuccessStatusCode)
                    {
                        return ExtractDigestFromHeaders(retryResp);
                    }
                }
            }

            if (resp.IsSuccessStatusCode)
            {
                return ExtractDigestFromHeaders(resp);
            }

            _logger.LogWarning("Uzak registry manifest HEAD isteği başarısız ({StatusCode}): {Url}", resp.StatusCode, manifestUrl);
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Uzak registry digest kontrolü sırasında hata: {Image}", image);
            return null;
        }
    }

    private static bool IsDigest(string? value) =>
        value is { Length: 71 } && value.StartsWith("sha256:", StringComparison.Ordinal) &&
        value.AsSpan(7).IndexOfAnyExcept("0123456789abcdef") < 0;

    private static string? ExtractDigestFromHeaders(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues("Docker-Content-Digest", out var headers))
        {
            var values = headers.Take(2).ToArray();
            if (values.Length != 1) return null;
            var digest = values[0].Trim();
            return IsDigest(digest) ? digest : null;
        }

        // Only a strong, explicitly formatted SHA-256 ETag is comparable.
        if (response.Headers.ETag is not { IsWeak: false } tag) return null;
        var etag = tag.Tag.Trim('"');
        return IsDigest(etag) ? etag : null;
    }

    public async Task<ContainerImageUpdateInfo> CheckContainerUpdateAsync(
        string containerId, 
        string imageName, 
        string? localImageId, 
        List<string>? repoDigests, 
        CancellationToken cancellationToken = default)
    {
        var parsed = ParseImage(imageName);
        var result = new ContainerImageUpdateInfo
        {
            ContainerId = containerId,
            Image = imageName,
            Registry = parsed.Registry,
            CheckedAt = DateTime.UtcNow
        };

        // A config ID and a registry manifest are not comparable.
        if (imageName.Contains('@') || imageName.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
        {
            var pin = imageName[(imageName.IndexOf('@') + 1)..];
            if (IsDigest(pin)) result.LocalDigest = pin;
            else result.Error = "Geçersiz sabit imaj özeti.";
            return result;
        }

        var digests = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var reference in repoDigests ?? [])
        {
            int at = reference.IndexOf('@');
            if (at <= 0 || at == reference.Length - 1) continue;
            string digest = reference[(at + 1)..].Trim();
            if (!IsDigest(digest)) continue;
            var candidate = ParseImage(reference[..at]);
            if (string.Equals(candidate.Registry, parsed.Registry, StringComparison.OrdinalIgnoreCase)
                && candidate.Repository == parsed.Repository)
                digests.Add(digest);
        }
        if (digests.Count == 0)
        {
            result.Error = "Bu depoya ait yerel manifest özeti bulunamadı.";
            return result;
        }
        result.LocalDigest = digests.First();

        var remoteDigest = await GetRemoteDigestAsync(imageName, cancellationToken);
        result.RemoteDigest = remoteDigest;

        if (string.IsNullOrEmpty(remoteDigest))
        {
            result.HasUpdate = false;
            result.Error = "Uzak registry digest bilgisi alınamadı veya imaj bulunamadı.";
            return result;
        }

        result.HasUpdate = !digests.Contains(remoteDigest.Trim());
        if (!result.HasUpdate) result.LocalDigest = remoteDigest.Trim();

        return result;
    }
}
