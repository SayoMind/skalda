using Skalda.Core.P2P.Firewall;

namespace Skalda.Core.Tests.P2P;

public sealed class WindowsFirewallCoordinatorTests
{
    private sealed class FakeFirewallCoordinator(FirewallStatus initialStatus) : IWindowsFirewallCoordinator
    {
        public FirewallStatus Status { get; set; } = initialStatus;
        public int ConfigureCalls { get; private set; }
        public int RemoveCalls { get; private set; }

        public FirewallCheckResult CheckStatus(string executablePath, int tcpPort) =>
            new(Status, executablePath, tcpPort, IWindowsFirewallCoordinator.MdnsUdpPort);

        public FirewallConfigureResult TryConfigureRules(string executablePath, int tcpPort)
        {
            ConfigureCalls++;
            if (Status == FirewallStatus.RestrictedByPolicy)
                return new FirewallConfigureResult(false, FirewallStatus.RestrictedByPolicy, "Blocked by GPO");
            Status = FirewallStatus.Allowed;
            return new FirewallConfigureResult(true, FirewallStatus.Allowed);
        }

        public FirewallConfigureResult TryRemoveRules(string executablePath)
        {
            RemoveCalls++;
            Status = FirewallStatus.NotConfigured;
            return new FirewallConfigureResult(true, FirewallStatus.NotConfigured);
        }
    }

    [Theory]
    [InlineData(FirewallStatus.Allowed)]
    [InlineData(FirewallStatus.NotConfigured)]
    [InlineData(FirewallStatus.Blocked)]
    [InlineData(FirewallStatus.PublicNetworkWarning)]
    [InlineData(FirewallStatus.RestrictedByPolicy)]
    public void CheckStatus_ReportsAllFiveStates_AndAdminSummaryScopesPrivateAndDomainOnly(FirewallStatus expected)
    {
        var fw = new FakeFirewallCoordinator(expected);
        var res = fw.CheckStatus(@"C:\Portable\Skalda\Skalda.exe", 47820);

        Assert.Equal(expected, res.Status);
        Assert.Contains("Private, Domain", res.AdminParametersSummary);
        Assert.DoesNotContain("Public", res.AdminParametersSummary);
        Assert.Contains("47820", res.AdminParametersSummary);
        Assert.Contains("5353", res.AdminParametersSummary);
    }

    [Fact]
    public void ConfigureRules_TransitionsNotConfiguredOrBlockedToAllowed_UnlessRestrictedByPolicy()
    {
        var fw = new FakeFirewallCoordinator(FirewallStatus.Blocked);
        var ok = fw.TryConfigureRules(@"C:\Portable\Skalda\Skalda.exe", 47820);
        Assert.True(ok.Success);
        Assert.Equal(FirewallStatus.Allowed, ok.ResultingStatus);

        var gpo = new FakeFirewallCoordinator(FirewallStatus.RestrictedByPolicy);
        var denied = gpo.TryConfigureRules(@"C:\Portable\Skalda\Skalda.exe", 47820);
        Assert.False(denied.Success);
        Assert.Equal(FirewallStatus.RestrictedByPolicy, denied.ResultingStatus);
    }

    [Fact]
    public void WinNet06_ElevationTargetsRunningExecutableOnly()
    {
        var args = FirewallPolicy.ElevationArguments(47820);
        Assert.Equal(["--configure-firewall", "--port", "47820"], args);
        Assert.Equal(Environment.ProcessPath, FirewallPolicy.ExecutableForConfiguration(args));
        Assert.Null(FirewallPolicy.ExecutableForConfiguration([.. args, "--EXE", "another.exe"]));
    }

    [Fact]
    public void WinNet07_MissingDiscoveryNeedsSetupButPublicWarningDoesNot()
    {
        Assert.True(FirewallPolicy.NeedsConfiguration(FirewallPolicy.RuleStatus(true, false, false)));
        Assert.True(FirewallPolicy.NeedsConfiguration(FirewallPolicy.RuleStatus(false, true, true)));
        var status = FirewallPolicy.RuleStatus(true, true, true);
        Assert.Equal(FirewallStatus.PublicNetworkWarning, status);
        Assert.False(FirewallPolicy.NeedsConfiguration(status));
    }
}
