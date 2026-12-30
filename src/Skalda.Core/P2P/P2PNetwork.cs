using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Skalda.Core.P2P;

public sealed record NetworkEndpointInfo(string Ip, string InterfaceName, string Kind, int Priority);

public sealed record NetworkAdapterCandidate(
    string Name,
    string Description,
    NetworkInterfaceType InterfaceType,
    int RawInterfaceType,
    IReadOnlyList<string> IPv4Addresses,
    bool HasGateway);

public sealed record LanNetworkSnapshot(IReadOnlyList<NetworkEndpointInfo> Endpoints, string PrimaryIp, bool IsVpnActive);

public sealed record P2PConnectUri(string Host, int Port, string? Fingerprint, string? SectionPageId, string? SectionTitle);

/// <summary>
/// Discovers active local IPv4 endpoints across Wi-Fi, Ethernet, and Windows/Android Mobile Hotspot,
/// strictly deprioritizing/excluding loopback, link-local (169.254.x.x), VPN tunnels (WireGuard, AmneziaWG,
/// sing-box, Wintun, TAP/TUN, OpenVPN, Tailscale, etc.), and virtual adapters (Hyper-V, WSL, VirtualBox, VMware),
/// while reporting whether an active VPN may interfere with LAN discovery.
/// </summary>
public static class P2PNetworkInterfaceHelper
{
    /// <summary>Windows IF_TYPE_PROP_VIRTUAL (53), commonly used by Wintun, WireGuard, AmneziaWG, and sing-box TUN adapters.</summary>
    public const int IfTypePropVirtual = 53;

    private static readonly string[] VirtualKeywords =
    [
        "vethernet", "hyper-v", "wsl", "virtualbox", "vbox", "vmware", "vmnet", "loopback",
        "bluetooth", "npcap", "teredo", "isatap", "docker", "virbr", "podman", "km-test", "microsoft wi-fi direct virtual"
    ];

    private static readonly string[] VpnKeywords =
    [
        "wireguard", "wintun", "amnezia", "amneziawg", "sing-box", "singbox", "sing-tun", "sing_tun",
        "xray", "v2ray", "clash", "mihomo", "nekoray", "nekobox", "hiddify", "outline", "tun2socks",
        "openvpn", "tap-windows", "tap-", "nordlynx", "tailscale", "zerotier", "mullvad", "protonvpn",
        "proton", "cloudflare", "warp", "radmin", "hamachi", "softether", "anyconnect", "fortinet",
        "globalprotect", "juniper", "pulse secure", "vpn", "l2tp", "pptp", "ipsec", "utun"
    ];

    public static bool IsVpnInterface(string name, string description = "", int rawInterfaceType = 0)
    {
        if (rawInterfaceType == IfTypePropVirtual)
        {
            var lower = $"{name} {description}".ToLowerInvariant();
            if (!lower.Contains("wi-fi direct", StringComparison.Ordinal) &&
                !lower.Contains("hotspot", StringComparison.Ordinal) &&
                !lower.Contains("hosted network", StringComparison.Ordinal))
                return true;
        }

        var n = name.Trim().ToLowerInvariant();
        var full = $"{n} {description.Trim().ToLowerInvariant()}";
        if (n.StartsWith("tun", StringComparison.Ordinal)
            || n.StartsWith("tap", StringComparison.Ordinal)
            || n.StartsWith("wg", StringComparison.Ordinal)
            || n.StartsWith("awg", StringComparison.Ordinal)
            || n.StartsWith("utun", StringComparison.Ordinal)
            || n.StartsWith("sing", StringComparison.Ordinal))
            return true;
        return VpnKeywords.Any(k => full.Contains(k, StringComparison.Ordinal));
    }

    public static bool IsVirtualInterface(string name, string description = "")
    {
        var full = $"{name.Trim().ToLowerInvariant()} {description.Trim().ToLowerInvariant()}";
        // Windows Mobile Hotspot uses "Microsoft Wi-Fi Direct Virtual Adapter" — allow Hotspot!
        if (full.Contains("wi-fi direct", StringComparison.Ordinal) || full.Contains("hotspot", StringComparison.Ordinal))
            return false;
        return VirtualKeywords.Any(k => full.Contains(k, StringComparison.Ordinal));
    }

    /// <summary>True for RFC 6598 CGNAT (100.64.0.0/10, Tailscale/VPN) or RFC 2544 fake-IP (198.18.0.0/15, sing-box/Clash TUN).</summary>
    public static bool IsLikelyTunnelSubnet(string ip)
    {
        if (!IPAddress.TryParse(ip, out var addr) || addr.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = addr.GetAddressBytes();
        if (b[0] == 100 && (b[1] & 0xC0) == 64) return true; // 100.64.0.0/10
        if (b[0] == 198 && (b[1] == 18 || b[1] == 19)) return true; // 198.18.0.0/15
        return false;
    }

    /// <summary>Pure adapter classifier &amp; prioritizer (unit-testable across arbitrary mock Win10/Win11 adapter topologies).</summary>
    public static LanNetworkSnapshot ClassifyAndOrderEndpoints(IEnumerable<NetworkAdapterCandidate> adapters)
    {
        var physicalResults = new List<NetworkEndpointInfo>();
        var isVpnActive = false;

        foreach (var adapter in adapters)
        {
            if (adapter.InterfaceType == NetworkInterfaceType.Loopback) continue;
            var validIps = adapter.IPv4Addresses
                .Where(ip => !string.IsNullOrWhiteSpace(ip)
                             && ip != "127.0.0.1"
                             && !ip.StartsWith("169.254.", StringComparison.Ordinal)
                             && ip != "0.0.0.0")
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var desc = $"{adapter.Name} {adapter.Description}".ToLowerInvariant();
            var isExplicitVpn = IsVpnInterface(adapter.Name, adapter.Description, rawInterfaceType: 0);
            if (!isExplicitVpn && IsVirtualInterface(adapter.Name, adapter.Description)) continue;

            bool TunnelAddress(string ip) => IsLikelyTunnelSubnet(ip) &&
                (!ip.StartsWith("100.", StringComparison.Ordinal) || adapter.InterfaceType is not
                    (NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ppp
                     or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT));
            var isVpn = isExplicitVpn
                        || adapter.InterfaceType is NetworkInterfaceType.Tunnel
                        || IsVpnInterface(adapter.Name, adapter.Description, adapter.RawInterfaceType)
                        || (validIps.Count > 0 && validIps.All(TunnelAddress));
            if (isVpn)
            {
                if (validIps.Count > 0) isVpnActive = true;
                continue;
            }

            if (validIps.Count == 0) continue;

            var isHotspot = desc.Contains("wi-fi direct", StringComparison.Ordinal)
                            || desc.Contains("hosted network", StringComparison.Ordinal)
                            || desc.Contains("hotspot", StringComparison.Ordinal);
            var isWifi = adapter.InterfaceType == NetworkInterfaceType.Wireless80211
                         || desc.Contains("wi-fi", StringComparison.Ordinal)
                         || desc.Contains("wifi", StringComparison.Ordinal)
                         || desc.Contains("wlan", StringComparison.Ordinal);
            var isEthernet = adapter.InterfaceType == NetworkInterfaceType.Ethernet
                             || adapter.InterfaceType == NetworkInterfaceType.GigabitEthernet
                             || adapter.InterfaceType == NetworkInterfaceType.FastEthernetT
                             || desc.Contains("ethernet", StringComparison.Ordinal)
                             || desc.Contains("realtek", StringComparison.Ordinal)
                             || desc.Contains("intel(r) ethernet", StringComparison.Ordinal);

            foreach (var ip in validIps)
            {
                if (TunnelAddress(ip))
                {
                    isVpnActive = true;
                    continue;
                }

                // Physical LAN/Wi-Fi with gateway takes top priority; then Hotspot; then physical without gateway; then other
                var priority = (isWifi || isEthernet) && adapter.HasGateway ? (isWifi ? 0 : 1)
                    : isHotspot || ip.StartsWith("192.168.137.", StringComparison.Ordinal) ? 2
                    : isWifi ? 3
                    : isEthernet ? 4
                    : 5;

                var kind = isHotspot || ip.StartsWith("192.168.137.", StringComparison.Ordinal) ? "Hotspot"
                    : isWifi ? "Wi-Fi"
                    : isEthernet ? "Ethernet"
                    : "LAN";

                physicalResults.Add(new NetworkEndpointInfo(ip, adapter.Name, kind, priority));
            }
        }

        var ordered = physicalResults
            .GroupBy(r => r.Ip, StringComparer.Ordinal)
            .Select(g => g.OrderBy(r => r.Priority).First())
            .OrderBy(r => r.Priority)
            .ThenBy(r => r.Ip, StringComparer.Ordinal)
            .DefaultIfEmpty(new NetworkEndpointInfo("127.0.0.1", "Loopback", "Local", 99))
            .ToList();

        return new LanNetworkSnapshot(ordered, ordered[0].Ip, isVpnActive);
    }

    public static LanNetworkSnapshot GetNetworkSnapshot()
    {
        var candidates = new List<NetworkAdapterCandidate>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                var props = ni.GetIPProperties();
                var ips = props.UnicastAddresses
                    .Where(ua => ua.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ua.Address))
                    .Select(ua => ua.Address.ToString())
                    .ToList();
                var hasGateway = props.GatewayAddresses.Any(g =>
                    g.Address.AddressFamily == AddressFamily.InterNetwork &&
                    !IPAddress.IsLoopback(g.Address) &&
                    !g.Address.Equals(IPAddress.Any));

                candidates.Add(new NetworkAdapterCandidate(
                    ni.Name,
                    ni.Description,
                    ni.NetworkInterfaceType,
                    (int)ni.NetworkInterfaceType,
                    ips,
                    hasGateway));
            }
        }
        catch
        {
            // Fallback gracefully on restricted environments
        }

        return ClassifyAndOrderEndpoints(candidates);
    }

    public static IReadOnlyList<NetworkEndpointInfo> GetActiveLanEndpoints() => GetNetworkSnapshot().Endpoints;

    public static IReadOnlyList<string> GetAllActiveLanIps() =>
        GetActiveLanEndpoints().Select(e => e.Ip).Where(ip => ip != "127.0.0.1").Distinct(StringComparer.Ordinal).ToList();

    public static string GetPrimaryLanIp() => GetNetworkSnapshot().PrimaryIp;

    public static bool IsVpnActive() => GetNetworkSnapshot().IsVpnActive;

    /// <summary>
    /// Orders candidate remote hosts so addresses on the same /24 LAN subnet as our active physical interfaces
    /// are tried first, followed by RFC1918 LAN addresses, leaving VPN/tunnel/other addresses last.
    /// </summary>
    public static IReadOnlyList<string> OrderCandidateHostsForLan(
        IEnumerable<string?> candidateHosts,
        IEnumerable<string>? localLanIps = null)
    {
        var localList = (localLanIps ?? GetAllActiveLanIps())
            .Where(ip => !string.IsNullOrWhiteSpace(ip) && ip != "127.0.0.1")
            .ToList();
        var localPrefixes24 = localList.Select(Subnet24Prefix).Where(p => p is not null).ToHashSet(StringComparer.Ordinal);
        var localPrefixes16 = localList.Select(Subnet16Prefix).Where(p => p is not null).ToHashSet(StringComparer.Ordinal);

        int Score(string host)
        {
            if (host is "127.0.0.1" or "localhost") return 1;
            if (!IPAddress.TryParse(host, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork) return 50;
            if (ip.Equals(IPAddress.Any)) return 999;
            if (IsLikelyTunnelSubnet(host)) return 80;
            var p24 = Subnet24Prefix(host);
            if (p24 is not null && localPrefixes24.Contains(p24)) return 0;
            var p16 = Subnet16Prefix(host);
            if (p16 is not null && localPrefixes16.Contains(p16)) return 10;
            var b = ip.GetAddressBytes();
            if (b[0] == 192 && b[1] == 168) return 20;
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return 25;
            if (b[0] == 10) return 35; // 10.x.x.x could be corporate LAN or VPN (like 10.40.8.128) — try after 192.168/same-subnet!
            return 60;
        }

        return candidateHosts
            .Where(h => !string.IsNullOrWhiteSpace(h))
            .Select(h => h!.Trim())
            .Where(h => h != "0.0.0.0")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(Score)
            .ToList();
    }

    /// <summary>Picks our best local LAN IP to advertise to <paramref name="targetHost"/> (prefers matching /24 subnet).</summary>
    public static string PickBestLocalIpForTarget(string targetHost)
    {
        if (targetHost is "127.0.0.1" or "localhost") return "127.0.0.1";
        var localIps = GetAllActiveLanIps();
        if (localIps.Count == 0) return GetPrimaryLanIp();
        var target24 = Subnet24Prefix(targetHost);
        if (target24 is not null)
        {
            var match = localIps.FirstOrDefault(ip => Subnet24Prefix(ip) == target24);
            if (match is not null) return match;
        }
        return localIps[0];
    }

    private static string? Subnet24Prefix(string ip)
    {
        var parts = ip.Split('.');
        return parts.Length == 4 ? $"{parts[0]}.{parts[1]}.{parts[2]}" : null;
    }

    private static string? Subnet16Prefix(string ip)
    {
        var parts = ip.Split('.');
        return parts.Length == 4 ? $"{parts[0]}.{parts[1]}" : null;
    }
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
