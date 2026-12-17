using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Skalda.Core.P2P;

public sealed record NetworkEndpointInfo(string Ip, string InterfaceName, string Kind, int Priority);

public sealed record LanNetworkSnapshot(IReadOnlyList<NetworkEndpointInfo> Endpoints, string PrimaryIp, bool IsVpnActive);

public sealed record P2PConnectUri(string Host, int Port, string? Fingerprint, string? SectionPageId, string? SectionTitle);

/// <summary>
/// Discovers active local IPv4 endpoints across Wi-Fi, Ethernet, and Windows/Android Mobile Hotspot,
/// strictly filtering out loopback, link-local (169.254.x.x), VPN tunnels (tun/wg/tap/WireGuard/OpenVPN),
/// and dead/virtual adapters, while reporting whether an active VPN may interfere with LAN discovery.
/// </summary>
public static class P2PNetworkInterfaceHelper
{
    private static readonly string[] VirtualKeywords =
    [
        "vethernet", "hyper-v", "wsl", "virtualbox", "vmware", "loopback", "bluetooth", "npcap", "teredo", "isatap", "docker", "virbr"
    ];

    private static readonly string[] VpnKeywords =
    [
        "wireguard", "wintun", "openvpn", "tap-windows", "tap-", "tun", "nordlynx", "tailscale",
        "zerotier", "mullvad", "protonvpn", "cloudflare", "warp", "vpn", "l2tp", "pptp", "ipsec", "ppp", "wg"
    ];

    public static bool IsVpnInterface(string name, string description = "")
    {
        var n = name.Trim().ToLowerInvariant();
        var full = $"{n} {description.Trim().ToLowerInvariant()}";
        if (n.StartsWith("tun", StringComparison.Ordinal)
            || n.StartsWith("tap", StringComparison.Ordinal)
            || n.StartsWith("wg", StringComparison.Ordinal)
            || n.StartsWith("ppp", StringComparison.Ordinal))
            return true;
        return VpnKeywords.Any(k => k.Length > 3 && full.Contains(k, StringComparison.Ordinal));
    }

    public static LanNetworkSnapshot GetNetworkSnapshot()
    {
        var results = new List<NetworkEndpointInfo>();
        var isVpnActive = false;
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                var desc = $"{ni.Name} {ni.Description}".ToLowerInvariant();
                var isVpn = ni.NetworkInterfaceType is NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp
                            || IsVpnInterface(ni.Name, ni.Description);
                if (isVpn)
                {
                    // Only flag VPN as active if it actually holds a non-loopback unicast IPv4/IPv6 address
                    var hasAddr = ni.GetIPProperties().UnicastAddresses
                        .Any(ua => !IPAddress.IsLoopback(ua.Address) && !ua.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal));
                    if (hasAddr) isVpnActive = true;
                    continue;
                }

                var isVirtual = VirtualKeywords.Any(k => desc.Contains(k, StringComparison.Ordinal));
                if (isVirtual) continue;

                var isWifi = ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211
                             || desc.Contains("wi-fi", StringComparison.Ordinal)
                             || desc.Contains("wifi", StringComparison.Ordinal)
                             || desc.Contains("wlan", StringComparison.Ordinal);
                var isHotspot = desc.Contains("wi-fi direct", StringComparison.Ordinal)
                                || desc.Contains("hosted network", StringComparison.Ordinal)
                                || desc.Contains("hotspot", StringComparison.Ordinal);

                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(ua.Address)) continue;
                    var ip = ua.Address.ToString();
                    if (ip.StartsWith("169.254.", StringComparison.Ordinal)) continue;

                    var priority = isHotspot || ip.StartsWith("192.168.137.", StringComparison.Ordinal) ? 0
                        : isWifi ? 1
                        : 2;

                    var kind = isHotspot || ip.StartsWith("192.168.137.", StringComparison.Ordinal) ? "Hotspot"
                        : isWifi ? "Wi-Fi"
                        : "Ethernet";

                    results.Add(new NetworkEndpointInfo(ip, ni.Name, kind, priority));
                }
            }
        }
        catch
        {
            // Fallback gracefully on restricted environments
        }

        var ordered = results
            .GroupBy(r => r.Ip, StringComparer.Ordinal)
            .Select(g => g.OrderBy(r => r.Priority).First())
            .OrderBy(r => r.Priority)
            .ThenBy(r => r.Ip, StringComparer.Ordinal)
            .DefaultIfEmpty(new NetworkEndpointInfo("127.0.0.1", "Loopback", "Local", 99))
            .ToList();

        return new LanNetworkSnapshot(ordered, ordered[0].Ip, isVpnActive);
    }

    public static IReadOnlyList<NetworkEndpointInfo> GetActiveLanEndpoints() => GetNetworkSnapshot().Endpoints;

    public static string GetPrimaryLanIp() => GetNetworkSnapshot().PrimaryIp;

    public static bool IsVpnActive() => GetNetworkSnapshot().IsVpnActive;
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
