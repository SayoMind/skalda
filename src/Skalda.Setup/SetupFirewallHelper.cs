using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace Skalda.Setup;

/// <summary>
/// Configures and removes Skalda's Inbound Private+Domain Windows Firewall rules via COM <c>HNetCfg.FwPolicy2</c>.
/// Never throws on permission denial so per-user installations succeed cleanly.
/// </summary>
internal static class SetupFirewallHelper
{
    private sealed class ComScope(object instance) : IDisposable
    {
        public void Dispose()
        {
            if (Marshal.IsComObject(instance)) Marshal.FinalReleaseComObject(instance);
        }
    }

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

    public static bool IsProcessElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static bool TryConfigureRules(string executablePath, int tcpPort = DefaultP2PTcpPort)
    {
        if (!IsProcessElevated())
            return TryConfigureRulesElevatedViaApp(executablePath, tcpPort);

        try
        {
            var policyType = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            var ruleType = Type.GetTypeFromProgID("HNetCfg.FWRule");
            if (policyType is null || ruleType is null) return false;

            dynamic policy = Activator.CreateInstance(policyType)!;
            using var policyScope = new ComScope((object)policy);
            dynamic rules = policy.Rules;
            using var rulesScope = new ComScope((object)rules);
            var normalizedExe = Path.GetFullPath(executablePath);

            TryRemoveByName(rules, TcpRuleName);
            TryRemoveByName(rules, UdpRuleName);

            AddRule(rules, ruleType, TcpRuleName, normalizedExe, NetFwIpProtocolTcp, tcpPort);
            AddRule(rules, ruleType, UdpRuleName, normalizedExe, NetFwIpProtocolUdp, MdnsUdpPort);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or COMException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static bool TryConfigureRulesElevatedViaApp(string executablePath, int tcpPort)
    {
        try
        {
            var normalizedExe = Path.GetFullPath(executablePath);
            if (!File.Exists(normalizedExe)) return false;
            var psi = new ProcessStartInfo(normalizedExe)
            {
                ArgumentList = { "--configure-firewall", "--port", tcpPort.ToString(System.Globalization.CultureInfo.InvariantCulture) },
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            using var proc = Process.Start(psi);
            if (proc is null) return false;
            if (!proc.WaitForExit(15_000)) return false;
            return proc.ExitCode == 0;
        }
        catch
        {
            // UAC cancelled by user (ERROR_CANCELLED = 1223) or restricted environment
            return false;
        }
    }

    internal static bool MatchesExecutablePath(string? ruleApplicationName, string normalizedExe)
    {
        if (string.IsNullOrWhiteSpace(ruleApplicationName)) return false;
        // System/UWP rules often use ms-appx://, %SystemRoot%\..., or non-path tokens that throw in Path.GetFullPath
        if (ruleApplicationName.Contains("://", StringComparison.Ordinal)) return false;
        try
        {
            var expanded = Environment.ExpandEnvironmentVariables(ruleApplicationName.Trim());
            return string.Equals(Path.GetFullPath(expanded), normalizedExe, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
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
            using var policyScope = new ComScope((object)policy);
            dynamic rules = policy.Rules;
            using var rulesScope = new ComScope((object)rules);
            var normalizedExe = Path.GetFullPath(executablePath);

            var toRemove = new List<string>();
            foreach (dynamic existing in rules)
            {
                using var existingScope = new ComScope((object)existing);
                try
                {
                    string name = existing.Name ?? "";
                    string? app = existing.ApplicationName;
                    if ((name.Equals(TcpRuleName, StringComparison.OrdinalIgnoreCase) ||
                        name.Equals(UdpRuleName, StringComparison.OrdinalIgnoreCase)) &&
                        MatchesExecutablePath(app, normalizedExe))
                    {
                        toRemove.Add(name);
                    }
                }
                catch
                {
                    // Skip malformed or system-protected rules (e.g. ms-appx://)
                }
            }
            if (toRemove.Count == 0) return true;
            if (!IsProcessElevated())
            {
                if (!MatchesExecutablePath(Path.Combine(AppContext.BaseDirectory, InstallerEngine.AppExe), normalizedExe))
                    return false;
                var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!)
                {
                    UseShellExecute = true, Verb = "runas", WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
                    ArgumentList = { "--remove-firewall" }
                };
                using var child = System.Diagnostics.Process.Start(start);
                return child != null && child.WaitForExit(60000) && child.ExitCode == 0;
            }
            foreach (var name in toRemove.Distinct(StringComparer.OrdinalIgnoreCase))
                rules.Remove(name);

            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or COMException or System.ComponentModel.Win32Exception)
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
        using var ruleScope = new ComScope((object)rule);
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
