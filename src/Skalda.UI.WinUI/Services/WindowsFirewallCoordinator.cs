using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Skalda.Core.P2P.Firewall;

namespace Skalda.UI.WinUI.Services;

/// <summary>
/// Native Windows Firewall integration via COM <c>HNetCfg.FwPolicy2</c> / <c>HNetCfg.FWRule</c>.
/// Strictly scopes rules to <c>Inbound</c> + <c>Private | Domain</c> profiles (never <c>Public</c>),
/// with zero <c>netsh</c> shell invocations or OS-locale dependencies.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsFirewallCoordinator : IWindowsFirewallCoordinator
{
    public const int DefaultP2PTcpPort = 47820;

    private const int NetFwProfileDomain = 1;
    private const int NetFwProfilePrivate = 2;
    private const int NetFwProfilePublic = 4;
    private const int PrivateAndDomainProfiles = NetFwProfileDomain | NetFwProfilePrivate; // 3

    private const int NetFwRuleDirIn = 1;
    private const int NetFwActionBlock = 0;
    private const int NetFwActionAllow = 1;
    private const int NetFwIpProtocolTcp = 6;
    private const int NetFwIpProtocolUdp = 17;

    private const string TcpRuleName = "Skalda P2P (TCP-In)";
    private const string UdpRuleName = "Skalda P2P Discovery (UDP-In)";

    public FirewallCheckResult CheckStatus(string executablePath, int tcpPort)
    {
        var normalizedExe = NormalizePath(executablePath);
        try
        {
            var policyType = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            if (policyType is null)
            {
                return new FirewallCheckResult(
                    FirewallStatus.RestrictedByPolicy,
                    normalizedExe,
                    tcpPort,
                    IWindowsFirewallCoordinator.MdnsUdpPort,
                    "HNetCfg.FwPolicy2 COM type unavailable.");
            }

            dynamic policy = Activator.CreateInstance(policyType)!;
            int currentProfiles = policy.CurrentProfileTypes;

            // Warn if the active network is strictly Public
            if ((currentProfiles & NetFwProfilePublic) != 0 &&
                (currentProfiles & PrivateAndDomainProfiles) == 0)
            {
                bool publicFwEnabled = policy.FirewallEnabled[NetFwProfilePublic];
                if (publicFwEnabled)
                {
                    return new FirewallCheckResult(
                        FirewallStatus.PublicNetworkWarning,
                        normalizedExe,
                        tcpPort,
                        IWindowsFirewallCoordinator.MdnsUdpPort,
                        "Active network profile is Public.");
                }
            }

            bool hasAllow = false;
            bool hasBlock = false;
            var portStr = tcpPort.ToString();

            foreach (dynamic rule in policy.Rules)
            {
                string? app = rule.ApplicationName;
                if (string.IsNullOrWhiteSpace(app)) continue;
                if (!string.Equals(NormalizePath(app), normalizedExe, StringComparison.OrdinalIgnoreCase)) continue;
                if ((int)rule.Direction != NetFwRuleDirIn) continue;
                if (!(bool)rule.Enabled) continue;

                int profiles = rule.Profiles;
                if ((profiles & PrivateAndDomainProfiles) == 0) continue;

                int action = rule.Action;
                if (action == NetFwActionBlock)
                {
                    hasBlock = true;
                }
                else if (action == NetFwActionAllow)
                {
                    int proto = rule.Protocol;
                    string? localPorts = rule.LocalPorts;
                    if (proto == NetFwIpProtocolTcp && (localPorts == "*" || localPorts == portStr))
                        hasAllow = true;
                }
            }

            if (hasBlock)
            {
                return new FirewallCheckResult(
                    FirewallStatus.Blocked,
                    normalizedExe,
                    tcpPort,
                    IWindowsFirewallCoordinator.MdnsUdpPort,
                    "A blocking inbound rule exists for Skalda.");
            }

            if (hasAllow)
            {
                return new FirewallCheckResult(
                    FirewallStatus.Allowed,
                    normalizedExe,
                    tcpPort,
                    IWindowsFirewallCoordinator.MdnsUdpPort);
            }

            bool privEnabled = policy.FirewallEnabled[NetFwProfilePrivate];
            bool domEnabled = policy.FirewallEnabled[NetFwProfileDomain];
            if (!privEnabled && !domEnabled)
            {
                return new FirewallCheckResult(
                    FirewallStatus.Allowed,
                    normalizedExe,
                    tcpPort,
                    IWindowsFirewallCoordinator.MdnsUdpPort,
                    "Firewall disabled on Private/Domain profiles.");
            }

            return new FirewallCheckResult(
                FirewallStatus.NotConfigured,
                normalizedExe,
                tcpPort,
                IWindowsFirewallCoordinator.MdnsUdpPort);
        }
        catch (UnauthorizedAccessException ex)
        {
            return new FirewallCheckResult(
                FirewallStatus.RestrictedByPolicy,
                normalizedExe,
                tcpPort,
                IWindowsFirewallCoordinator.MdnsUdpPort,
                ex.Message);
        }
        catch (COMException ex)
        {
            return new FirewallCheckResult(
                FirewallStatus.RestrictedByPolicy,
                normalizedExe,
                tcpPort,
                IWindowsFirewallCoordinator.MdnsUdpPort,
                ex.Message);
        }
    }

    public FirewallConfigureResult TryConfigureRules(string executablePath, int tcpPort)
    {
        var normalizedExe = NormalizePath(executablePath);
        try
        {
            var policyType = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            var ruleType = Type.GetTypeFromProgID("HNetCfg.FWRule");
            if (policyType is null || ruleType is null)
                return new FirewallConfigureResult(false, FirewallStatus.RestrictedByPolicy, "Windows Firewall COM API unavailable.");

            dynamic policy = Activator.CreateInstance(policyType)!;
            dynamic rules = policy.Rules;

            // Remove old Skalda P2P rules or conflicting Block rules for this executable
            var toRemove = new List<string>();
            foreach (dynamic existing in rules)
            {
                string name = existing.Name ?? "";
                string? app = existing.ApplicationName;
                bool isSkaldaRule = name.Equals(TcpRuleName, StringComparison.OrdinalIgnoreCase) ||
                                    name.Equals(UdpRuleName, StringComparison.OrdinalIgnoreCase);
                bool isBlockingSelf = !string.IsNullOrWhiteSpace(app) &&
                                      string.Equals(NormalizePath(app), normalizedExe, StringComparison.OrdinalIgnoreCase) &&
                                      (int)existing.Direction == NetFwRuleDirIn &&
                                      (int)existing.Action == NetFwActionBlock;
                if (isSkaldaRule || isBlockingSelf)
                    toRemove.Add(name);
            }
            foreach (var name in toRemove.Distinct(StringComparer.OrdinalIgnoreCase))
                rules.Remove(name);

            AddInboundAllowRule(rules, ruleType, TcpRuleName, normalizedExe, NetFwIpProtocolTcp, tcpPort);
            AddInboundAllowRule(rules, ruleType, UdpRuleName, normalizedExe, NetFwIpProtocolUdp, IWindowsFirewallCoordinator.MdnsUdpPort);

            var check = CheckStatus(normalizedExe, tcpPort);
            return new FirewallConfigureResult(check.Status == FirewallStatus.Allowed || check.Status == FirewallStatus.PublicNetworkWarning, check.Status);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or COMException)
        {
            return new FirewallConfigureResult(false, FirewallStatus.RestrictedByPolicy, ex.Message);
        }
    }

    public FirewallConfigureResult TryRemoveRules(string executablePath)
    {
        var normalizedExe = NormalizePath(executablePath);
        try
        {
            var policyType = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            if (policyType is null)
                return new FirewallConfigureResult(false, FirewallStatus.RestrictedByPolicy);

            dynamic policy = Activator.CreateInstance(policyType)!;
            dynamic rules = policy.Rules;
            var toRemove = new List<string>();
            foreach (dynamic existing in rules)
            {
                string name = existing.Name ?? "";
                string? app = existing.ApplicationName;
                if (name.Equals(TcpRuleName, StringComparison.OrdinalIgnoreCase) ||
                    name.Equals(UdpRuleName, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(app) && string.Equals(NormalizePath(app), normalizedExe, StringComparison.OrdinalIgnoreCase)))
                {
                    toRemove.Add(name);
                }
            }
            foreach (var name in toRemove.Distinct(StringComparer.OrdinalIgnoreCase))
                rules.Remove(name);

            return new FirewallConfigureResult(true, FirewallStatus.NotConfigured);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or COMException)
        {
            return new FirewallConfigureResult(false, FirewallStatus.RestrictedByPolicy, ex.Message);
        }
    }

    /// <summary>
    /// Launches <c>Skalda.exe --configure-firewall --port &lt;tcpPort&gt;</c> with UAC elevation (<c>Verb = "runas"</c>)
    /// so portable users can add clean Private+Domain rules in one click.
    /// </summary>
    public static async Task<bool> RequestElevatedConfigureAsync(string executablePath, int tcpPort)
    {
        try
        {
            var psi = new ProcessStartInfo(executablePath, $"--configure-firewall --port {tcpPort}")
            {
                UseShellExecute = true,
                Verb = "runas"
            };
            using var proc = Process.Start(psi);
            if (proc is null) return false;
            await proc.WaitForExitAsync().ConfigureAwait(false);
            return proc.ExitCode == 0;
        }
        catch
        {
            // User declined UAC or elevation failed
            return false;
        }
    }

    private static void AddInboundAllowRule(dynamic rules, Type ruleType, string name, string exePath, int protocol, int port)
    {
        dynamic rule = Activator.CreateInstance(ruleType)!;
        rule.Name = name;
        rule.Description = "Allow Skalda LAN peer-to-peer collaboration on Private and Domain networks.";
        rule.ApplicationName = exePath;
        rule.Protocol = protocol;
        rule.LocalPorts = port.ToString();
        rule.Direction = NetFwRuleDirIn;
        rule.Profiles = PrivateAndDomainProfiles;
        rule.Action = NetFwActionAllow;
        rule.Enabled = true;
        rules.Add(rule);
    }

    private static string NormalizePath(string path)
    {
        try { return Path.GetFullPath(path).TrimEnd('\\', '/'); }
        catch { return path.Trim(); }
    }
}
