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

/// <summary>Decisions shared by the Windows adapter, CLI and collaboration UI.</summary>
public static class FirewallPolicy
{
    public static FirewallStatus RuleStatus(bool tcp, bool mdns, bool publicOnly) =>
        !tcp || !mdns ? FirewallStatus.NotConfigured :
        publicOnly ? FirewallStatus.PublicNetworkWarning : FirewallStatus.Allowed;

    public static bool NeedsConfiguration(FirewallStatus status) =>
        status is FirewallStatus.NotConfigured or FirewallStatus.Blocked;

    public static string[] ElevationArguments(int port) =>
        ["--configure-firewall", "--port", port.ToString(System.Globalization.CultureInfo.InvariantCulture)];

    public static string? ExecutableForConfiguration(string[] args) =>
        args.Any(a => a.Equals("--exe", StringComparison.OrdinalIgnoreCase)) ? null : Environment.ProcessPath;
}

public interface IWindowsFirewallCoordinator
{
    public const int MdnsUdpPort = 5353;

    FirewallCheckResult CheckStatus(string executablePath, int tcpPort);
    FirewallConfigureResult TryConfigureRules(string executablePath, int tcpPort);
    FirewallConfigureResult TryRemoveRules(string executablePath);
}
