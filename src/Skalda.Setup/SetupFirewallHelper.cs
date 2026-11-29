using System.Runtime.InteropServices;

namespace Skalda.Setup;

/// <summary>
/// Configures and removes Skalda's Inbound Private+Domain Windows Firewall rules via COM <c>HNetCfg.FwPolicy2</c>.
/// Never throws on permission denial so per-user installations succeed cleanly.
/// </summary>
internal static class SetupFirewallHelper
{
    public const int DefaultP2PTcpPort = 47820;
    public const int MdnsUdpPort = 5353;

    private const int NetFwProfileDomain = 1;
    private const int NetFwProfilePrivate = 2;
    private const int PrivateAndDomainProfiles = NetFwProfileDomain | NetFwProfilePrivate;
    private const int NetFwRuleDirIn = 1;
    private const int NetFwActionAllow = 1;
    private const int NetFwIpProtocolTcp = 6;
    private const int NetFwIpProtocolUdp = 17;

    internal const string TcpRuleName = "Skalda P2P (TCP-In)";
    internal const string UdpRuleName = "Skalda P2P Discovery (UDP-In)";

    public static bool TryConfigureRules(string executablePath, int tcpPort = DefaultP2PTcpPort)
    {
        try
        {
            var policyType = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            var ruleType = Type.GetTypeFromProgID("HNetCfg.FWRule");
            if (policyType is null || ruleType is null) return false;

            dynamic policy = Activator.CreateInstance(policyType)!;
            dynamic rules = policy.Rules;
            var normalizedExe = Path.GetFullPath(executablePath);

            TryRemoveByName(rules, TcpRuleName);
            TryRemoveByName(rules, UdpRuleName);

            AddRule(rules, ruleType, TcpRuleName, normalizedExe, NetFwIpProtocolTcp, tcpPort);
            AddRule(rules, ruleType, UdpRuleName, normalizedExe, NetFwIpProtocolUdp, MdnsUdpPort);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or COMException)
        {
            return false;
        }
    }

    public static bool TryRemoveRules(string executablePath)
    {
        try
        {
            var policyType = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            if (policyType is null) return false;

            dynamic policy = Activator.CreateInstance(policyType)!;
            dynamic rules = policy.Rules;
            var normalizedExe = Path.GetFullPath(executablePath);

            var toRemove = new List<string>();
            foreach (dynamic existing in rules)
            {
                string name = existing.Name ?? "";
                string? app = existing.ApplicationName;
                if (name.Equals(TcpRuleName, StringComparison.OrdinalIgnoreCase) ||
                    name.Equals(UdpRuleName, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(app) && string.Equals(Path.GetFullPath(app), normalizedExe, StringComparison.OrdinalIgnoreCase)))
                {
                    toRemove.Add(name);
                }
            }
            foreach (var name in toRemove.Distinct(StringComparer.OrdinalIgnoreCase))
                rules.Remove(name);

            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or COMException)
        {
            return false;
        }
    }

    private static void TryRemoveByName(dynamic rules, string name)
    {
        try { rules.Remove(name); } catch { /* ignore if not present */ }
    }

    private static void AddRule(dynamic rules, Type ruleType, string name, string exePath, int protocol, int port)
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
}
