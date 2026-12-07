using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Skalda.Core.P2P.Firewall;

namespace Skalda.UI.WinUI.Services;

/// <summary>
/// Native Windows Firewall integration via COM <c>HNetCfg.FwPolicy2</c> / <c>HNetCfg.FWRule</c>.
/// Strictly scopes rules to <c>Inbound</c> + <c>Private | Domain</c> profiles (never <c>Public</c>),
/// releases COM wrappers deterministically, and avoids <c>netsh</c> shell invocations or OS-locale dependencies.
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
        object? policyObj = null;
        object? rulesObj = null;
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

            policyObj = Activator.CreateInstance(policyType)!;
            dynamic policy = policyObj;
            int currentProfiles = policy.CurrentProfileTypes;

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
            rulesObj = policy.Rules;
            dynamic rules = rulesObj!;

            foreach (dynamic rule in rules)
            {
                try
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
                        if (proto == NetFwIpProtocolTcp && PortMatches(localPorts, tcpPort))
                            hasAllow = true;
                    }
                }
                finally
                {
                    ReleaseCom(rule);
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
        catch (Exception ex) when (ex is UnauthorizedAccessException or COMException)
        {
            return new FirewallCheckResult(
                FirewallStatus.RestrictedByPolicy,
                normalizedExe,
                tcpPort,
                IWindowsFirewallCoordinator.MdnsUdpPort,
                ex.Message);
        }
        finally
        {
            ReleaseCom(rulesObj);
            ReleaseCom(policyObj);
        }
    }

    public static bool PortMatches(string? localPorts, int targetPort)
    {
        if (string.IsNullOrWhiteSpace(localPorts) || localPorts == "*")
            return true;
        foreach (var part in localPorts.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part == "*") return true;
            var dash = part.IndexOf('-');
            if (dash > 0 &&
                int.TryParse(part[..dash], out var lo) &&
                int.TryParse(part[(dash + 1)..], out var hi) &&
                targetPort >= lo && targetPort <= hi)
            {
                return true;
            }
            if (int.TryParse(part, out var exact) && exact == targetPort)
                return true;
        }
        return false;
    }

    public FirewallConfigureResult TryConfigureRules(string executablePath, int tcpPort)
    {
        var normalizedExe = NormalizePath(executablePath);
        object? policyObj = null;
        object? rulesObj = null;
        try
        {
            var policyType = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            var ruleType = Type.GetTypeFromProgID("HNetCfg.FWRule");
            if (policyType is null || ruleType is null)
                return new FirewallConfigureResult(false, FirewallStatus.RestrictedByPolicy, "Windows Firewall COM API unavailable.");

            policyObj = Activator.CreateInstance(policyType)!;
            dynamic policy = policyObj;
            rulesObj = policy.Rules;
            dynamic rules = rulesObj!;

            var toRemove = new List<string>();
            foreach (dynamic existing in rules)
            {
                try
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
                finally
                {
                    ReleaseCom(existing);
                }
            }
            foreach (var name in toRemove)
                rules.Remove(name);

            AddInboundAllowRule(rules, ruleType, TcpRuleName, normalizedExe, NetFwIpProtocolTcp, tcpPort);
            AddInboundAllowRule(rules, ruleType, UdpRuleName, normalizedExe, NetFwIpProtocolUdp, IWindowsFirewallCoordinator.MdnsUdpPort);

            var check = CheckStatus(normalizedExe, tcpPort);
            return new FirewallConfigureResult(check.Status is FirewallStatus.Allowed or FirewallStatus.PublicNetworkWarning, check.Status);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or COMException)
        {
            return new FirewallConfigureResult(false, FirewallStatus.RestrictedByPolicy, ex.Message);
        }
        finally
        {
            ReleaseCom(rulesObj);
            ReleaseCom(policyObj);
        }
    }

    public FirewallConfigureResult TryRemoveRules(string executablePath)
    {
        object? policyObj = null;
        object? rulesObj = null;
        try
        {
            var policyType = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            if (policyType is null)
                return new FirewallConfigureResult(false, FirewallStatus.RestrictedByPolicy);

            policyObj = Activator.CreateInstance(policyType)!;
            dynamic policy = policyObj;
            rulesObj = policy.Rules;
            dynamic rules = rulesObj!;
            var toRemove = new List<string>();
            foreach (dynamic existing in rules)
            {
                try
                {
                    string name = existing.Name ?? "";
                    if (name.Equals(TcpRuleName, StringComparison.OrdinalIgnoreCase) ||
                        name.Equals(UdpRuleName, StringComparison.OrdinalIgnoreCase))
                    {
                        toRemove.Add(name);
                    }
                }
                finally
                {
                    ReleaseCom(existing);
                }
            }
            foreach (var name in toRemove)
                rules.Remove(name);

            return new FirewallConfigureResult(true, FirewallStatus.NotConfigured);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or COMException)
        {
            return new FirewallConfigureResult(false, FirewallStatus.RestrictedByPolicy, ex.Message);
        }
        finally
        {
            ReleaseCom(rulesObj);
            ReleaseCom(policyObj);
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
            return false;
        }
    }

    private static void AddInboundAllowRule(dynamic rules, Type ruleType, string name, string exePath, int protocol, int port)
    {
        object? ruleObj = null;
        try
        {
            ruleObj = Activator.CreateInstance(ruleType)!;
            dynamic rule = ruleObj;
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
        finally
        {
            ReleaseCom(ruleObj);
        }
    }

    private static void ReleaseCom(object? obj)
    {
        if (obj is not null && Marshal.IsComObject(obj))
        {
            try { Marshal.FinalReleaseComObject(obj); }
            catch { /* ignore already-released RCW */ }
        }
    }

    private static string NormalizePath(string path)
    {
        try { return Path.GetFullPath(path).TrimEnd('\\', '/'); }
        catch { return path.Trim(); }
    }
}
