using Skalda.Core.Identity;
using Skalda.Core.P2P;
using Skalda.Core.P2P.Firewall;
using Skalda.Core.Theming;
using Skalda.ViewModels.Collaboration;
using Skalda.ViewModels.Settings;

namespace Skalda.ViewModels.Tests;

public sealed class P2PUiAndDesignComplianceTests
{
    private sealed class CountingFirewall : IWindowsFirewallCoordinator
    {
        public int CheckCalls { get; private set; }
        public FirewallCheckResult CheckStatus(string executablePath, int tcpPort)
        {
            CheckCalls++;
            return new FirewallCheckResult(FirewallStatus.NotConfigured, executablePath, tcpPort, 5353);
        }
        public FirewallConfigureResult TryConfigureRules(string executablePath, int tcpPort) =>
            new(true, FirewallStatus.Allowed);
        public FirewallConfigureResult TryRemoveRules(string executablePath) =>
            new(true, FirewallStatus.NotConfigured);
    }

    [Fact]
    public async Task P2PDisabled_DoesNotProbeFirewallOrOpenSockets()
    {
        var fw = new CountingFirewall();
        await using var coord = new P2PCoordinator("p1");
        await using var vm = new P2PViewModel(coord, fw);

        Assert.False(vm.HostRunning);
        Assert.Equal(0, fw.CheckCalls);
        Assert.True(vm.IsAnonymousBlocked);
    }

    [Fact]
    public async Task AnonymousConnect_ShowsInlineError()
    {
        await using var coord = new P2PCoordinator("p-anon");
        await using var vm = new P2PViewModel(coord);
        vm.DirectAddressInput = "127.0.0.1:47820";
        await vm.ConnectDirectCommand.ExecuteAsync(null);
        Assert.False(string.IsNullOrWhiteSpace(vm.DirectConnectError));
    }

    [Fact]
    public async Task PresenceBadges_MeetWcagAaContrast_InLightAndDarkThemes()
    {
        await using var coord = new P2PCoordinator("p1");
        await using var vm = new P2PViewModel(coord);
        // Simulate presence badge computation via AdaptiveContrastEngine
        var lightBg = new Rgb(255, 255, 255);
        var darkBg = new Rgb(32, 32, 32);

        foreach (var bg in new[] { lightBg, darkBg })
        {
            var adapted = AdaptiveContrastEngine.AdaptAccentForContrast(new Rgb(37, 99, 235), bg, AdaptiveContrastEngine.UiRatio);
            var ink = AdaptiveContrastEngine.SelectBestInk([adapted], AdaptiveContrastEngine.TextRatio);
            Assert.True(Wcag.Contrast(ink, adapted) >= Wcag.AaNormalText);
        }
    }
}
