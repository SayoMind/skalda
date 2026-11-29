using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Skalda.Core.P2P;

public sealed record NetworkEndpointInfo(string Ip, string InterfaceName, string Kind, int Priority);

public sealed record P2PConnectUri(string Host, int Port, string? Fingerprint, string? SectionPageId, string? SectionTitle);

/// <summary>
/// Discovers active local IPv4 endpoints across Wi-Fi, Ethernet, and Windows/Android Mobile Hotspot,
/// filtering out loopback, link-local (169.254.x.x), and dead/virtual adapters.
/// </summary>
public static class P2PNetworkInterfaceHelper
{
    private static readonly string[] VirtualKeywords =
    [
        "vethernet", "hyper-v", "wsl", "virtualbox", "vmware", "loopback", "bluetooth", "npcap", "teredo", "isatap"
    ];

    public static IReadOnlyList<NetworkEndpointInfo> GetActiveLanEndpoints()
    {
        var results = new List<NetworkEndpointInfo>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

                var desc = $"{ni.Name} {ni.Description}".ToLowerInvariant();
                var isVirtual = VirtualKeywords.Any(k => desc.Contains(k, StringComparison.Ordinal));
                var isWifi = ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 || desc.Contains("wi-fi", StringComparison.Ordinal) || desc.Contains("wifi", StringComparison.Ordinal) || desc.Contains("wlan", StringComparison.Ordinal);
                var isHotspot = desc.Contains("wi-fi direct", StringComparison.Ordinal) || desc.Contains("hosted network", StringComparison.Ordinal) || desc.Contains("hotspot", StringComparison.Ordinal);

                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(ua.Address)) continue;
                    var ip = ua.Address.ToString();
                    if (ip.StartsWith("169.254.", StringComparison.Ordinal)) continue;

                    var priority = isHotspot || ip.StartsWith("192.168.137.", StringComparison.Ordinal) ? 0
                        : isWifi && !isVirtual ? 1
                        : !isVirtual ? 2
                        : 10;

                    var kind = isHotspot || ip.StartsWith("192.168.137.", StringComparison.Ordinal) ? "Hotspot"
                        : isWifi ? "Wi-Fi"
                        : isVirtual ? "Virtual"
                        : "Ethernet";

                    results.Add(new NetworkEndpointInfo(ip, ni.Name, kind, priority));
                }
            }
        }
        catch
        {
            // Fallback gracefully on restricted environments
        }

        return results
            .Where(r => r.Priority < 10)
            .OrderBy(r => r.Priority)
            .ThenBy(r => r.Ip, StringComparer.Ordinal)
            .DefaultIfEmpty(new NetworkEndpointInfo("127.0.0.1", "Loopback", "Local", 99))
            .ToList();
    }

    public static string GetPrimaryLanIp() => GetActiveLanEndpoints()[0].Ip;
}

/// <summary>
/// Builds and parses <c>skalda-p2p://</c> connection URIs for QR code pairing and 1-click Android/Windows join.
/// </summary>
public static class P2PQrPayload
{
    public const string Scheme = "skalda-p2p";

    public static string BuildUri(string host, int port, string? keyFingerprint, string? sectionPageId, string? sectionTitle = null)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"{Scheme}://connect?host={Uri.EscapeDataString(host)}&port={port}");
        if (!string.IsNullOrWhiteSpace(keyFingerprint))
            sb.Append($"&fp={Uri.EscapeDataString(keyFingerprint)}");
        if (!string.IsNullOrWhiteSpace(sectionPageId))
            sb.Append($"&section={Uri.EscapeDataString(sectionPageId)}");
        if (!string.IsNullOrWhiteSpace(sectionTitle))
            sb.Append($"&name={Uri.EscapeDataString(sectionTitle)}");
        return sb.ToString();
    }

    public static bool TryParseUri(string input, out P2PConnectUri? parsed)
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(input)) return false;
        if (!Uri.TryCreate(input.Trim(), UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, Scheme, StringComparison.OrdinalIgnoreCase)) return false;

        var query = ParseQuery(uri.Query);
        if (!query.TryGetValue("host", out var host) || string.IsNullOrWhiteSpace(host)) return false;
        if (!query.TryGetValue("port", out var portStr) || !int.TryParse(portStr, out var port) || port is < 1 or > 65535) return false;

        query.TryGetValue("fp", out var fp);
        query.TryGetValue("section", out var section);
        query.TryGetValue("name", out var name);
        parsed = new P2PConnectUri(host, port, fp, section, name);
        return true;
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var trimmed = query.TrimStart('?');
        if (string.IsNullOrEmpty(trimmed)) return dict;
        foreach (var part in trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) continue;
            var k = Uri.UnescapeDataString(part[..eq]);
            var v = Uri.UnescapeDataString(part[(eq + 1)..]);
            dict[k] = v;
        }
        return dict;
    }
}
