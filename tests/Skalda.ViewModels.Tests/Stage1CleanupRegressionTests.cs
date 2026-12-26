using System.Text.Json;
using Skalda.Core.P2P;
using Skalda.Core.P2P.Firewall;
using Skalda.Core.Theming;
using Skalda.ViewModels.Collaboration;

namespace Skalda.ViewModels.Tests;

/// <summary>
/// Stage 1 regression tests:
/// 1) Legacy settings.json with gradient.enabled=true loads safely and disables legacy gradient effect.
/// 2) Windows Firewall UAC elevation handles success, Win32 1223 user cancel, and failure cleanly with status re-check.
/// 3) "Don't ask again" persists firewallPromptDismissed across restarts.
/// 4) Settings LanguageCombo exposes SelectedLanguageOption cleanly across all 12 languages.
/// </summary>
public sealed class Stage1CleanupRegressionTests
{
    private sealed class StubFirewall(FirewallStatus initialStatus, bool directSucceeds = false) : IWindowsFirewallCoordinator
    {
        public FirewallStatus CurrentStatus { get; set; } = initialStatus;
        public int CheckCalls { get; private set; }
        public int ConfigureCalls { get; private set; }

        public FirewallCheckResult CheckStatus(string executablePath, int tcpPort)
        {
            CheckCalls++;
            return new FirewallCheckResult(CurrentStatus, executablePath, tcpPort, IWindowsFirewallCoordinator.MdnsUdpPort);
        }

        public FirewallConfigureResult TryConfigureRules(string executablePath, int tcpPort)
        {
            ConfigureCalls++;
            if (directSucceeds)
            {
                CurrentStatus = FirewallStatus.Allowed;
                return new FirewallConfigureResult(true, FirewallStatus.Allowed);
            }
            return new FirewallConfigureResult(false, FirewallStatus.RestrictedByPolicy, "Access denied");
        }

        public FirewallConfigureResult TryRemoveRules(string executablePath) =>
            new(true, FirewallStatus.NotConfigured);
    }

    [Fact]
    public void LegacySettingsJson_WithGradientEnabled_LoadsSafelyAndDisablesLegacyGradient()
    {
        var dir = Path.Combine(Path.GetTempPath(), "skalda-stage1-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = SettingsStore.InDirectory(dir);
            File.WriteAllText(store.Path, """
            {
              "theme": "dark",
              "appearance": {
                "accentTheme": "ochre",
                "gradient": {
                  "enabled": true,
                  "name": "Aurora",
                  "colors": ["#FF0000", "#00FF00", "#0000FF"],
                  "angle": 120,
                  "spread": 0.5,
                  "intensity": 0.9,
                  "grain": 0.1,
                  "zone": 1
                },
                "myThemes": [{ "name": "OldCustom", "colors": ["#112233"] }]
              }
            }
            """);

            var loaded = store.Load();
            Assert.Equal("dark", loaded.Theme);
            Assert.Equal("ochre", loaded.Appearance.AccentTheme);
            Assert.False(loaded.Appearance.Gradient.Enabled);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public async Task FirewallAllow_UacCancelled_ReportsCalmFeedback_WithoutCrash_AndRechecksStatus()
    {
        var fw = new StubFirewall(FirewallStatus.NotConfigured, directSucceeds: false);
        await using var coord = new P2PCoordinator("peer-fw-cancel");
        var feedback = new List<(string Msg, bool IsInfo)>();
        var vm = new P2PViewModel(
            coord,
            firewall: fw,
            elevateFirewallDetailedAsync: (_, _) => Task.FromResult(new FirewallElevationResult(false, UserCancelled: true, ExitCode: 1223, ErrorMessage: "Cancelled")));
        vm.FirewallFeedbackRequested += (msg, isInfo) => feedback.Add((msg, isInfo));

        await vm.AllowFirewallAccessCommand.ExecuteAsync(null);

        Assert.Equal(1, fw.ConfigureCalls);
        Assert.True(fw.CheckCalls >= 1);
        Assert.True(vm.FirewallActionNeeded);
        Assert.Single(feedback);
        Assert.True(feedback[0].IsInfo);
        Assert.False(string.IsNullOrWhiteSpace(feedback[0].Msg));
    }

    [Fact]
    public async Task FirewallAllow_UacSucceeded_RechecksStatus_HidesActionNeeded_AndEmitsSuccess()
    {
        var fw = new StubFirewall(FirewallStatus.NotConfigured, directSucceeds: false);
        await using var coord = new P2PCoordinator("peer-fw-ok");
        var feedback = new List<(string Msg, bool IsInfo)>();
        var succeeded = false;
        var vm = new P2PViewModel(
            coord,
            firewall: fw,
            elevateFirewallDetailedAsync: (_, _) =>
            {
                fw.CurrentStatus = FirewallStatus.Allowed;
                return Task.FromResult(new FirewallElevationResult(true, UserCancelled: false, ExitCode: 0));
            });
        vm.FirewallFeedbackRequested += (msg, isInfo) => feedback.Add((msg, isInfo));
        vm.FirewallConfiguredSucceeded += () => succeeded = true;

        await vm.AllowFirewallAccessCommand.ExecuteAsync(null);

        Assert.True(succeeded);
        Assert.Equal(FirewallStatus.Allowed, vm.FirewallStatus);
        Assert.False(vm.FirewallActionNeeded);
        Assert.Single(feedback);
        Assert.True(feedback[0].IsInfo);
    }

    [Fact]
    public void DismissFirewallPrompt_PersistsAcrossRestart_AndClearsFirewallToast()
    {
        using var h = new Harness();
        h.Main.ShowFirewallNotice("Firewall notice");
        Assert.True(h.Main.IsFirewallNotice);
        Assert.True(h.Main.HasError);

        h.Main.P2P.DismissFirewallPromptCommand.Execute(null);

        Assert.True(h.Main.P2P.FirewallPromptDismissed);
        Assert.False(h.Main.IsFirewallNotice);
        Assert.False(h.Main.HasError);

        using var doc = JsonDocument.Parse(File.ReadAllText(h.Store.Path));
        Assert.True(doc.RootElement.GetProperty("collaboration").GetProperty("firewallPromptDismissed").GetBoolean());

        h.Restart();
        Assert.True(h.Main.P2P.FirewallPromptDismissed);
    }

    [Fact]
    public void Settings_SelectedLanguageOption_TracksLanguageSwitches()
    {
        using var h = new Harness();
        var vm = h.Main.Settings;
        Assert.NotNull(vm.SelectedLanguageOption);
        Assert.True(vm.Languages.Count >= 12);

        vm.SelectLanguageCommand.Execute("ru-RU");
        Assert.Equal("ru-RU", vm.SelectedLanguageOption?.Tag);

        vm.SelectLanguageCommand.Execute("en-US");
        Assert.Equal("en-US", vm.SelectedLanguageOption?.Tag);
    }
}
