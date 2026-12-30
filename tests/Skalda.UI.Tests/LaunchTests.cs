using System.Drawing;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Skalda.Core;
using Skalda.Core.Editing;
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
        SettingsHub.Category(s, "Storage & Backups", "StorageStatusText");
        var status = s.ById("StorageStatusText");
        Assert.NotNull(s.ById("OpenVaultFolderButton"));
        Assert.StartsWith("Local storage ready", status.Name);
        Assert.Contains("FTS5 on", status.Name);
    }

    [Theory]
    [InlineData("SettingsButton", "SettingsTitle", "SettingsClose")]
    [InlineData("SidebarSearchButton", "SearchBox", "CloseSearchButton")]
    [InlineData("TrashButton", "TrashFilter", "CloseTrashButton")]
    public void ClosingDuringOverlayExit_TerminatesNormally(string open, string marker, string dismiss)
    {
        using var s = new AppSession();
        s.ById(open).AsButton().Invoke();
        SettingsHub.Settled(s, marker);
        s.ById(dismiss).AsButton().Invoke();
        s.MainWindow.Close();
        var exitCode = s.WaitForExitCode(10000);
        Assert.True(exitCode.HasValue, "Skalda did not exit within 10 seconds during the transition");
        Assert.Equal(0, exitCode.Value);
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
    public void DockedSidebarAndCaptionControlsRemainAccessible()
    {
        using var s = new AppSession(extraArgs: ["--viewport", "1280x720@1", "--language", "en-US"]);
        Assert.True(s.ById("VaultSwitcher").BoundingRectangle.Right <= s.ById("PageTabs").BoundingRectangle.Left);
        s.ById("TrashButton").AsButton().Invoke();
        Assert.False(s.ById("EmptyTrashButton").IsEnabled);
        s.ById("CloseTrashButton").AsButton().Invoke();
        var maximize = s.ById("WindowMaximizeButton");
        var initial = maximize.Name;
        maximize.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => maximize.Name != initial));
        maximize.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => maximize.Name == initial));
        var duplicates = s.MainWindow.FindAllDescendants(cf => cf.ByControlType(ControlType.Button))
            .Where(b => b.AutomationId is "Minimize-Restore" or "Maximize-Restore" or "Close").ToArray();
        Assert.Empty(duplicates);
    }

    [Fact]
    public void Caption_MinimizeAndCloseRespondToClicks()
    {
        using var s = new AppSession();
        var window = s.MainWindow.Patterns.Window.Pattern;
        s.ById("WindowMinimizeButton").Click();
        Assert.True(AppSession.WaitUntil(() => window.WindowVisualState.Value == WindowVisualState.Minimized));
        window.SetWindowVisualState(WindowVisualState.Normal);
        Assert.True(AppSession.WaitUntil(() => window.WindowVisualState.Value == WindowVisualState.Normal));
        s.MainWindow.SetForeground();
        Assert.True(AppSession.WaitUntilStable(() => s.ById("WindowCloseButton").BoundingRectangle.ToString()));
        s.ById("WindowCloseButton").Click();
        Assert.Equal(0, s.WaitForExitCode(8000));
    }

    [Fact]
    public void Caption_PointerAndKeyboardRemainUsable()
    {
        using var s = new AppSession();
        var window = s.MainWindow.Patterns.Window.Pattern;
        var maximize = s.ById("WindowMaximizeButton");
        maximize.Click();
        Assert.True(AppSession.WaitUntil(() => window.WindowVisualState.Value == WindowVisualState.Maximized));
        Assert.True(AppSession.WaitUntilStable(() => maximize.BoundingRectangle.ToString()));
        maximize.Click();
        Assert.True(AppSession.WaitUntil(() => window.WindowVisualState.Value == WindowVisualState.Normal));
        Assert.True(AppSession.WaitUntilStable(() => maximize.BoundingRectangle.ToString()));
        Kbd.TypeSimultaneously(VirtualKeyShort.ALT, VirtualKeyShort.F4);
        Assert.Equal(0, s.WaitForExitCode(8000));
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

    [Fact]
    public void WinUi03_CorruptBlockLaunchesInOriginalVaultAndLogsId()
    {
        var root = Directory.CreateTempSubdirectory("skalda-launch-").FullName;
        try
        {
            string id;
            using (var ws = Workspace.Create(Path.Combine(root, "vault"), "Test"))
            {
                var editor = ws.CreateEditor();
                var page = Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), "Healthy page");
                editor.Commit(page);
                var block = Ops.Paragraph(page.Block.Id, ws.Blocks.KeyAtEnd(page.Block.Id), "text");
                editor.Commit(block);
                id = block.Block.Id;
                using var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                {
                    DataSource = Path.Combine(root, "vault", "skalda.db"), Pooling = false
                }.ToString());
                db.Open();
                using var cmd = db.CreateCommand();
                cmd.CommandText = "UPDATE blocks SET content='[{t:broken', props='{bad' WHERE id=@id";
                cmd.Parameters.AddWithValue("@id", id);
                cmd.ExecuteNonQuery();
            }
            using var s = new AppSession(root);
            Assert.True(AppSession.WaitUntil(() => s.TreeHas("Healthy page")));
            Assert.True(AppSession.WaitUntil(() => Directory.EnumerateFiles(Path.Combine(s.SettingsDir, "logs"), "*.log")
                .Any(path => File.ReadAllText(path).Contains(id, StringComparison.Ordinal))));
            Assert.False(s.App.HasExited);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void WinUi01_WinUi02_OverlaysRenderAndDismissAcrossFiveCycles()
    {
        using var s = new AppSession();
        s.ById("PageTitleBox");
        var window = s.MainWindow.BoundingRectangle;
        var center = new Rectangle(window.Left + window.Width / 2 - 60, window.Top + window.Height / 2 - 45, 120, 90);
        int Difference(Bitmap a, Bitmap b)
        {
            var changed = 0;
            for (var y = 0; y < a.Height; y += 3)
                for (var x = 0; x < a.Width; x += 3)
                    if (a.GetPixel(x, y) != b.GetPixel(x, y)) changed++;
            return changed;
        }
        foreach (var (open, marker) in new[] { ("SettingsButton", "SettingsClose"),
            ("SidebarSearchButton", "SearchBox"), ("TrashButton", "CloseTrashButton") })
        {
            using var closed = s.GrabRect(center);
            for (var cycle = 0; cycle < 5; cycle++)
            {
                s.ById(open).AsButton().Invoke();
                var control = s.ById(marker);
                Thread.Sleep(450);
                using var visible = s.GrabRect(center);
                Assert.True(Difference(closed, visible) > 400, $"{open} invisible on cycle {cycle + 1}");
                if (cycle is 1 or 4)
                    Mouse.Click(new Point(window.Left + window.Width / 2, window.Top + 18));
                else if (cycle == 2 || marker == "SearchBox")
                    s.Shortcut(VirtualKeyShort.ESCAPE);
                else control.AsButton().Invoke();
                Assert.True(AppSession.WaitUntil(() => s.Find(marker) is null, 4), $"{open} failed to dismiss on cycle {cycle + 1}");
            }
        }
    }

    [Fact]
    public void WinUi06_AppearanceOpensOnFirstPointerPress()
    {
        using var s = new AppSession();
        s.ById("PageTitleBox");
        for (int i = 0; i < 5; i++)
        {
            var window = s.MainWindow.BoundingRectangle;
            Mouse.MoveTo(new Point(window.Left + 50, window.Bottom - 100));
            Thread.Sleep(250);
            var b = s.ById("PageColorButton").BoundingRectangle;
            Mouse.Click(new Point(b.Left + b.Width / 2, b.Top + b.Height / 2));
            Assert.True(AppSession.WaitUntil(() => s.Find("PageColor_cream") != null, 3));
            s.Shortcut(VirtualKeyShort.ESCAPE);
            Assert.True(AppSession.WaitUntil(() => s.Find("PageColor_cream") == null, 3));
        }
    }

    [Fact]
    public void WinUi05_ActiveRailTileFollowsLiveTheme()
    {
        using var s = new AppSession(extraArgs: ["--viewport", "1280x720@1"]);
        s.ById("PageTitleBox");
        if (s.Find("CollapsedPagesRail") == null) s.ById("SidebarToggleButton").AsButton().Invoke();
        double Brightness(string theme)
        {
            SettingsHub.Category(s, "Appearance & Themes", "ThemeCombo");
            s.ById("ThemeCombo").AsComboBox().Select(theme);
            SettingsHub.Close(s);
            Thread.Sleep(450);
            var tile = s.ById("CollapsedPageTile").BoundingRectangle;
            using var image = s.GrabRect(tile);
            return Enumerable.Range(4, image.Height - 8).Average(y => image.GetPixel(image.Width - 6, y).GetBrightness());
        }
        var dark = Brightness("Dark");
        Assert.True(Brightness("Light") > dark + 0.35);
    }
}
