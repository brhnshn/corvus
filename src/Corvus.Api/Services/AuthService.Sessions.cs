using System.Net;
using System.Security.Cryptography;

namespace Corvus.Api.Services;

// Oturum belirteci yaşam döngüsü (RAM önbelleği + SQLite kalıcılığı) ve ters proxy başlık doğrulaması
public sealed class SessionStoreException() : Exception("Session storage unavailable.");

public partial class AuthService
{
    public static void CleanExpiredSessions()
    {
        var now = DateTime.UtcNow;
        foreach (var kvp in ActiveSessions)
        {
            if (now >= kvp.Value.ExpiresAt)
            {
                ActiveSessions.TryRemove(kvp.Key, out _);
            }
        }
    }

    // SQLite is authoritative whenever a repository is configured. Never repopulate
    // a process cache from a read racing a committed logout.
    public async Task<string> GenerateSessionTokenAsync(string username)
    {
        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var expiresAt = DateTime.UtcNow.AddDays(7);
        if (_sessionRepo == null)
        {
            CleanExpiredSessions();
            ActiveSessions[token] = new SessionItem(username, expiresAt);
        }
        else
        {
            try { await _sessionRepo.CreateSessionAsync(token, username, expiresAt); }
            catch (Exception) { throw new SessionStoreException(); }
        }
        return token;
    }

    public async Task<(bool IsValid, string? Username)> ValidateSessionTokenAsync(string? token)
    {
        if (!_authEnabled) return (true, "anonymous");
        if (string.IsNullOrWhiteSpace(token)) return (false, null);
        if (_sessionRepo == null)
        {
            if (ActiveSessions.TryGetValue(token, out var session) && DateTime.UtcNow < session.ExpiresAt)
                return (true, session.Username);
            ActiveSessions.TryRemove(token, out _);
            return (false, null);
        }

        try
        {
            var (exists, username, expiresAt) = await _sessionRepo.GetSessionAsync(token);
            if (exists && username != null && DateTime.UtcNow < expiresAt)
                return (true, username);
            if (exists) await _sessionRepo.DeleteSessionAsync(token);
            return (false, null);
        }
        catch (Exception) { throw new SessionStoreException(); }
    }

    public async Task InvalidateSessionTokenAsync(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return;
        if (_sessionRepo != null)
        {
            try { await _sessionRepo.DeleteSessionAsync(token); }
            catch (Exception) { throw new SessionStoreException(); }
        }
        ActiveSessions.TryRemove(token, out _);
    }

    public string? CheckProxyAuthHeader(IHeaderDictionary headers, IPAddress? remoteIp = null)
    {
        // Güvenlik Sertleştirmesi (CWE-306 / CWE-290 Engelleme):
        // Ters proxy başlıkları varsayılan olarak kabul edilmez.
        // Sadece CORVUS_TRUST_PROXY_HEADERS=true ve güvenilir IP (Loopback veya CORVUS_TRUSTED_PROXIES) ise işletilir.
        if (!_trustProxyHeaders)
        {
            return null;
        }

        if (remoteIp != null && !IPAddress.IsLoopback(remoteIp))
        {
            string? trustedProxies = Environment.GetEnvironmentVariable("CORVUS_TRUSTED_PROXIES");
            if (string.IsNullOrWhiteSpace(trustedProxies))
            {
                return null;
            }

            var allowedIps = trustedProxies.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (!allowedIps.Contains(remoteIp.ToString()))
            {
                return null;
            }
        }

        string[] candidateHeaders = [
            "Tailscale-User-Login",
            "Cf-Access-Authenticated-User-Email",
            "Remote-User",
            "X-Forwarded-User"
        ];

        foreach (var h in candidateHeaders)
        {
            if (headers.TryGetValue(h, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return value.ToString().Trim();
            }
        }

        return null;
    }
}
