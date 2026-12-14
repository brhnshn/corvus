using Corvus.Api.Services.Uptime.Checkers;

namespace Corvus.Api.Services.Uptime;

// Servis kaydedilirken HTTP denetim hedefini ve metodunu doğrular. Denetim türü sınıflandırması
// UptimeCheckerService.CheckSingleServiceAsync ile aynıdır: docker/ping/tcp dışındaki her hedef HTTP olarak denetlenir.
public static class ServiceCheckConfigValidator
{
    public const string InvalidMethodMessage = "Geçersiz HTTP metodu.";
    public const string InvalidUrlMessage = "Geçerli bir HTTP veya HTTPS denetim adresi belirtilmelidir.";

    // Hata yoksa null, varsa kullanıcıya gösterilecek mesajı döner
    public static string? Validate(string? checkType, string? url, string? healthCheckUrl, string? httpMethod)
    {
        if (!string.IsNullOrWhiteSpace(httpMethod) && !IsValidHttpMethod(httpMethod))
        {
            return InvalidMethodMessage;
        }

        string? targetUrl = !string.IsNullOrWhiteSpace(healthCheckUrl) ? healthCheckUrl : url;
        if (string.IsNullOrWhiteSpace(targetUrl) || !IsHttpCheck(checkType, targetUrl))
        {
            return null;
        }

        string normalized = NetworkAddressResolver.NormalizeHttpUrl(targetUrl);
        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrEmpty(uri.Host))
        {
            return InvalidUrlMessage;
        }

        return null;
    }

    private static bool IsValidHttpMethod(string method)
    {
        try
        {
            _ = new HttpMethod(method.Trim().ToUpperInvariant());
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static bool IsHttpCheck(string? checkType, string targetUrl)
    {
        if (string.Equals(checkType, "none", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(checkType, "docker", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(checkType, "ping", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(checkType, "tcp", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (targetUrl.StartsWith("ping://", StringComparison.OrdinalIgnoreCase) ||
            targetUrl.StartsWith("tcp://", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Docker kaynaklı servislerde de hedef doluysa HTTP denetimi yapılır (boş hedef docker denetimine düşer)
        return true;
    }
}
