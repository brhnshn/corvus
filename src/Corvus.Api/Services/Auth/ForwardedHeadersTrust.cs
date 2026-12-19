using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace Corvus.Api.Services.Auth;

/// <summary>
/// X-Forwarded-For / X-Forwarded-Proto başlıklarının hangi eş (peer) adreslerinden kabul edileceğini belirler.
/// Varsayılan: loopback + özel ağlar (RFC 1918, IPv6 ULA); Docker ağındaki Caddy/Nginx/Traefik gibi ters vekiller böylece
/// ek ayar gerektirmeden çalışır. İnternetten doğrudan gelen bir istemci sahte X-Forwarded-For ile istemci IP'sini
/// (dolayısıyla giriş hız sınırı anahtarını) değiştiremez. <c>CORVUS_KNOWN_PROXIES</c> (virgülle ayrılmış IP veya CIDR)
/// tanımlanırsa özel ağ varsayılanının yerine geçer; loopback her zaman güvenilirdir.
/// </summary>
public static class ForwardedHeadersTrust
{
    public const string EnvVar = "CORVUS_KNOWN_PROXIES";

    // UseForwardedHeaders öncesindeki gerçek TCP eşi; SSO başlık güveni X-Forwarded-For'a değil buna bakar
    public const string PeerIpItemKey = "Corvus_PeerIp";

    private static readonly string[] DefaultPrivateNetworks =
    [
        "10.0.0.0/8",
        "172.16.0.0/12",
        "192.168.0.0/16",
        "fc00::/7"
    ];

    // Seçenekleri yapılandırır ve ayrıştırılamayan girdileri döner (başlangıçta uyarı olarak loglanır)
    public static IReadOnlyList<string> Apply(ForwardedHeadersOptions options, string? configuredValue)
    {
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();

        // Loopback her zaman güvenilir. İki liste de boş kalırsa ASP.NET Core her eşe güvenir; bu yüzden asla boş bırakılmaz.
        options.KnownIPNetworks.Add(new System.Net.IPNetwork(IPAddress.Parse("127.0.0.0"), 8));
        options.KnownProxies.Add(IPAddress.IPv6Loopback);

        IEnumerable<string> entries = string.IsNullOrWhiteSpace(configuredValue)
            ? DefaultPrivateNetworks
            : configuredValue.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        var invalid = new List<string>();
        foreach (var entry in entries)
        {
            if (TryParseNetwork(entry, out var network))
            {
                options.KnownIPNetworks.Add(network);
            }
            else if (IPAddress.TryParse(entry, out var address))
            {
                options.KnownProxies.Add(address);
            }
            else
            {
                invalid.Add(entry);
            }
        }

        return invalid;
    }

    public static IPAddress? GetPeerAddress(HttpContext context)
    {
        return context.Items.TryGetValue(PeerIpItemKey, out var value) && value is IPAddress peer
            ? peer
            : context.Connection.RemoteIpAddress;
    }

    private static bool TryParseNetwork(string entry, out System.Net.IPNetwork network)
    {
        network = default;
        int slash = entry.IndexOf('/');
        if (slash <= 0 || slash == entry.Length - 1)
        {
            return false;
        }

        if (!IPAddress.TryParse(entry.AsSpan(0, slash), out var prefix) ||
            !int.TryParse(entry.AsSpan(slash + 1), out int prefixLength))
        {
            return false;
        }

        int maxLength = prefix.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? 128 : 32;
        if (prefixLength < 0 || prefixLength > maxLength)
        {
            return false;
        }

        // Existing configurations may specify a host address with a CIDR suffix.
        var bytes = prefix.GetAddressBytes();
        for (int bit = prefixLength; bit < maxLength; bit++)
            bytes[bit / 8] &= (byte)~(1 << (7 - bit % 8));
        network = new System.Net.IPNetwork(new IPAddress(bytes), prefixLength);
        return true;
    }
}
