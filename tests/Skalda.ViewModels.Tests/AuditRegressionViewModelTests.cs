using Skalda.ViewModels;
using Skalda.ViewModels.BlockEditor;

namespace Skalda.ViewModels.Tests;

public sealed class AuditRegressionViewModelTests
{
    [Fact]
    public void MainViewModel_PrepareForCloseOrSwitch_DisposesP2PAndReleasesPort()
    {
        using var h = new Harness();
        h.Dialogs.ProfileFormResult = new ProfileForm("P2P Owner", "", "🦊", null);
        h.Main.Identity.CreateLocalCommand.Execute(null);
        Assert.True(h.Main.P2P.IsAuthenticated);

        h.Main.P2P.Coordinator.StartHost(0, enableDiscovery: false);
        Assert.True(h.Main.P2P.Coordinator.IsRunning);

        h.Main.PrepareForCloseOrSwitch("switch");

        Assert.False(h.Main.P2P.Coordinator.IsRunning);
        Assert.Null(h.Main.P2P.Coordinator.LocalSectionForkProvider);
        Assert.Null(h.Main.P2P.Coordinator.LocalSectionTreeProvider);
    }

    [Fact]
    public void PageTabViewModel_ZeroByteCoverAsset_ReportsHasCoverFalse()
    {
        using var h = new Harness();
        var tab = h.Main.SelectedTab!;
        using var empty = new MemoryStream([]);
        var asset = h.Main.Workspace.Assets.Import(empty, "broken.png", "image/png");
        tab.SetCoverCommand.Execute(asset.Reference);

        Assert.False(tab.HasCover);
    }

    [Fact]
    public void BlockViewModel_NormalizesCodeLanguageAliases()
    {
        Assert.Equal("c#", BlockViewModel.NormalizeCodeLanguage("csharp"));
        Assert.Equal("c#", BlockViewModel.NormalizeCodeLanguage("CS"));
        Assert.Equal("javascript", BlockViewModel.NormalizeCodeLanguage("js"));
        Assert.Equal("typescript", BlockViewModel.NormalizeCodeLanguage("ts"));
        Assert.Equal("python", BlockViewModel.NormalizeCodeLanguage("py"));
        Assert.Equal("yaml", BlockViewModel.NormalizeCodeLanguage("yml"));
        Assert.Equal("plain", BlockViewModel.NormalizeCodeLanguage("unknown-lang-xyz"));
    }

    [Fact]
    public void SettingsViewModel_CliLanguageOverride_SelectsActiveLanguageCheckmark()
    {
        using var h = new Harness();
        h.Main.Settings.SelectLanguage("ru-RU");
        Assert.Equal("ru-RU", h.Main.Settings.Languages.Single(l => l.IsSelected).Tag);

        // Simulate --language en-US CLI override over saved ru-RU setting (BUG-39)
        h.Loc.SetLanguage("en-US");
        h.Main.Settings.CliLanguageOverride = "en-US";

        var selected = h.Main.Settings.Languages.Single(l => l.IsSelected);
        Assert.Equal("en-US", selected.Tag);
    }
}
