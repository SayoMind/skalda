namespace Skalda.Core.P2P.Firewall;

public enum FirewallStatus
{
    Allowed = 0,
    NotConfigured = 1,
    Blocked = 2,
    PublicNetworkWarning = 3,
    RestrictedByPolicy = 4
}

public sealed record FirewallCheckResult(
    FirewallStatus Status,
    string ExecutablePath,
    int TcpPort,
    int UdpPort,
    string? Details = null)
{
    public string AdminParametersSummary =>
        $"Application: {ExecutablePath}\n" +
        $"Protocol/Port 1: TCP Inbound {TcpPort} (Profiles: Private, Domain)\n" +
        $"Protocol/Port 2: UDP Inbound {UdpPort} (mDNS Discovery, Profiles: Private, Domain)";
}

public sealed record FirewallConfigureResult(
    bool Success,
    FirewallStatus ResultingStatus,
    string? ErrorMessage = null);

public sealed record FirewallElevationResult(
    bool Success,
    bool UserCancelled = false,
    int? ExitCode = null,
    string? ErrorMessage = null);

/// <summary>
/// Platform abstraction for inspecting and configuring Windows Firewall rules for Skalda P2P
/// without shell/netsh popups or OS-locale fragility.
/// </summary>
public interface IWindowsFirewallCoordinator
{
    public const int MdnsUdpPort = 5353;

    FirewallCheckResult CheckStatus(string executablePath, int tcpPort);
    FirewallConfigureResult TryConfigureRules(string executablePath, int tcpPort);
    FirewallConfigureResult TryRemoveRules(string executablePath);
}
