using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace Skalda.UI.Tests;

// UI tests drive a real desktop window; run them one at a time.
[CollectionDefinition("UI", DisableParallelization = true)]
public class UiCollection;

[Collection("UI")]
public class LaunchTests
{
    [Fact]
    public void App_Launches_ShowsMainWindow_WithStorageReady()
    {
        using var s = new AppSession();

        Assert.Equal("Skalda", s.MainWindow.Title);

        // the diagnostics left the sidebar: Settings → Storage & Backups shows them, next to "Open database folder"
        Assert.Null(s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("Sidebar"))?.FindFirstDescendant(cf => cf.ByAutomationId("StorageStatusText")));
        s.ById("SettingsButton").AsButton().Invoke();
        var item = Flaui.Retry(() => s.ById("SettingsNav").FindFirstDescendant(cf => cf.ByName("Storage & Backups")));
        Assert.NotNull(item);
        item!.Click();
        var status = s.ById("StorageStatusText");
        Assert.NotNull(s.ById("OpenVaultFolderButton"));
        Assert.StartsWith("Local storage ready", status.Name);
        Assert.Contains("FTS5 on", status.Name);
    }

    [Fact]
    public void NewVault_ShowsWelcomePage_InTreeAndTab()
    {
        using var s = new AppSession();
        Assert.True(AppSession.WaitUntil(() => s.TreeHas("Getting started")));
        Assert.NotNull(s.ByName("Getting started", s.ById("PageTabs")));
        Assert.Equal("Getting started", s.ById("PageTitleBox").AsTextBox().Text);
        Assert.True(File.Exists(Path.Combine(s.VaultDir, "skalda.db")));
    }

    [Fact]
    public void App_Window_CanBeMaximizedAndRestored()
    {
        using var s = new AppSession();
        var wp = s.MainWindow.Patterns.Window.Pattern;

        wp.SetWindowVisualState(WindowVisualState.Maximized);
        Assert.True(AppSession.WaitUntil(() => wp.WindowVisualState.Value == WindowVisualState.Maximized), "window maximizes");

        wp.SetWindowVisualState(WindowVisualState.Normal);
        Assert.True(AppSession.WaitUntil(() => wp.WindowVisualState.Value == WindowVisualState.Normal), "window restores");
    }
}
