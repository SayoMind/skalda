using System.Text.Json;
using Skalda.Core.Databases;
using Skalda.Core.Saving;
using Skalda.Core.Session;
using Skalda.ViewModels.Databases;

namespace Skalda.ViewModels.Tests;

/// <summary>
/// "Continue where you left off": the open tabs (order, the active one), scroll positions, the caret block and database views come
/// back after a restart; the session is written continuously (600 ms after the last change) so a crash loses nothing; pages trashed
/// meanwhile are skipped; each person has their own session; switched off, the app starts on the first page only.
/// </summary>
public class SessionRestoreTests
{
    private static string Page(Harness h, string title)
    {
        var id = h.Main.CreatePage();
        var meta = h.Main.Workspace.Blocks.GetPageMeta(id)!;
        h.Main.Editor.Commit([new Skalda.Core.Editing.SetPageMeta(id, meta with { Title = title })]);
        return id;
    }

    [Fact]
    public void TabsOrderActiveTabScrollAndFocus_ComeBackAfterARestart()
    {
        using var h = new Harness();
        var a = Page(h, "A");
        var b = Page(h, "B");
        var c = Page(h, "C");
        var para = h.Main.Workspace.Blocks.GetChildren(b).FirstOrDefault()?.Id ?? AddParagraph(h, b);
        var order = h.Main.Tabs.Select(t => t.PageId).ToList();
        h.Main.Tabs.Single(t => t.PageId == a).ReportScroll(420.5, 0);
        h.Main.Tabs.Single(t => t.PageId == b).ReportScroll(1280, 64);
        h.Main.Tabs.Single(t => t.PageId == b).ReportFocus(para, 3);
        h.Main.SelectedTab = h.Main.Tabs.Single(t => t.PageId == b);

        h.Restart();

        Assert.Equal(order, h.Main.Tabs.Select(t => t.PageId).ToList());
        Assert.Equal(b, h.Main.SelectedTab!.PageId);
        var tabA = h.Main.Tabs.Single(t => t.PageId == a);
        var tabB = h.Main.Tabs.Single(t => t.PageId == b);
        Assert.Equal(420.5, tabA.PendingScroll);
        Assert.Equal(1280, tabB.PendingScroll);
        Assert.Equal(64, tabB.PendingHorizontalScroll);
        Assert.Equal(para, tabB.PendingFocusBlockId);
        Assert.Null(h.Main.Tabs.Single(t => t.PageId == c).PendingScroll); // never scrolled: stays at the top
        // the view applies the position once the content is laid out; it is then no longer pending
        tabB.ScrollRestored();
        Assert.Null(tabB.PendingScroll);
        Assert.Equal(1280, tabB.ScrollOffset);
    }

    private static string AddParagraph(Harness h, string page)
    {
        var op = Skalda.Core.Editing.Ops.Paragraph(page, h.Main.Workspace.Blocks.KeyAtEnd(page), "text");
        h.Main.Editor.Commit(op);
        return op.Block.Id;
    }

    [Fact]
    public void TheSession_IsWrittenContinuously_600msAfterTheLastChange_SoACrashLosesNothing()
    {
        var now = DateTimeOffset.UtcNow;
        var clock = new ManualSaveScheduler(() => now);
        using var h = new Harness(scheduler: clock);
        var a = Page(h, "Alpha");
        clock.RunDue();
        now += TimeSpan.FromSeconds(5);
        clock.RunDue(); // whatever was pending is written
        var file = h.Main.SessionPath;
        var before = File.ReadAllText(file);

        var tab = h.Main.Tabs.Single(t => t.PageId == a);
        tab.ReportScroll(100, 0);
        now += TimeSpan.FromMilliseconds(300);
        tab.ReportScroll(250, 0); // a burst of scroll events
        now += TimeSpan.FromMilliseconds(500);
        clock.RunDue();
        Assert.Equal(before, File.ReadAllText(file)); // 500 ms after the last event: not yet
        now += TimeSpan.FromMilliseconds(150);
        clock.RunDue();
        var saved = JsonSerializer.Deserialize<SessionState>(File.ReadAllText(file))!;
        Assert.Equal(250, saved.Vaults.Values.Single().Tabs.Single(t => t.PageId == a).ScrollOffset);

        // a "crash": the view model is never disposed; a new one reads what was written
        var store = new SessionStateStore(file);
        Assert.Equal(250, store.Load().Vaults.Values.Single().Tabs.Single(t => t.PageId == a).ScrollOffset);
        Assert.False(File.Exists(file + ".tmp"));
    }

    [Fact]
    public void ATabWhosePageWasTrashed_IsSkippedQuietly()
    {
        using var h = new Harness();
        var keep = Page(h, "Keep");
        var gone = Page(h, "Gone");
        h.Main.SelectedTab = h.Main.Tabs.Single(t => t.PageId == gone);
        h.Main.Dispose();
        // the page goes to the trash while the session still lists it (e.g. from another window or a sync)
        using (var ws = Skalda.Core.Workspace.Open(h.VaultDir, h.Clock))
            ws.CreateEditor().Commit([new Skalda.Core.Editing.DeleteBlock(gone)]);
        h.Restart();
        Assert.DoesNotContain(h.Main.Tabs, t => t.PageId == gone);
        Assert.Contains(h.Main.Tabs, t => t.PageId == keep);
        Assert.NotNull(h.Main.SelectedTab);
        Assert.Null(h.Main.ErrorMessage);
    }

    [Fact]
    public void SwitchedOff_TheNextStartOpensOnlyTheFirstPage()
    {
        using var h = new Harness();
        var first = h.Main.Workspace.Blocks.GetChildren(null).First(x => x.IsPageLike).Id;
        Page(h, "One");
        Page(h, "Two");
        Assert.True(h.Main.Settings.RestoreSession); // on by default
        h.Main.Settings.RestoreSession = false;
        Assert.False(JsonDocument.Parse(File.ReadAllText(h.Store.Path)).RootElement.GetProperty("restoreSession").GetBoolean());

        h.Restart();
        Assert.Equal([first], h.Main.Tabs.Select(t => t.PageId));
        Assert.Null(h.Main.SavedWindowGeometry);

        h.Main.Settings.RestoreSession = true;
        Page(h, "Three");
        h.Restart();
        Assert.Equal(2, h.Main.Tabs.Count);
    }

    [Fact]
    public void EachPerson_HasTheirOwnSession()
    {
        using var h = new Harness();
        var mine = Page(h, "Mine");
        h.Main.Dispose();

        // another person on the same PC: their own settings folder, so their own session file
        var otherDir = Path.Combine(h.Root, "settings", "users", "other");
        var otherStore = SettingsStore.InDirectory(otherDir);
        using (var other = new MainViewModel(VaultLauncher.Open(h.VaultDir, otherStore.Load(), h.Clock), otherStore.Load(), otherStore, h.Dialogs, h.Loc,
                   new Skalda.Core.Identity.IdentityService(Path.Combine(otherDir, "profiles.json"), new Skalda.Core.Identity.PlainSecretProtector())))
        {
            Assert.DoesNotContain(other.Tabs, t => t.PageId == mine);
            Assert.NotEqual(Path.GetFullPath(other.SessionPath), Path.GetFullPath(Path.Combine(h.SettingsDir, "session.json")));
        }
        Assert.True(File.Exists(Path.Combine(otherDir, "session.json")));

        h.Restart();
        Assert.Contains(h.Main.Tabs, t => t.PageId == mine);
    }

    [Fact]
    public void TheDatabaseView_ComesBack()
    {
        using var h = new Harness();
        var info = h.Main.Workspace.Databases.CreateDatabase(h.Main.Editor, null, h.Main.Workspace.Blocks.KeyAtEnd(null), "Tasks", inline: false);
        h.Main.Workspace.Databases.AddView(h.Main.Editor, info.DatabaseId, "Board", ViewTypes.Board);
        h.Main.OpenPage(info.DatabaseId);
        var db = new DatabaseViewModel(h.Main, info.DatabaseId);
        Assert.Equal(ViewTypes.Table, db.ViewType);
        db.SelectedView = db.Views.Single(v => v.Type == ViewTypes.Board);

        h.Restart();
        var again = new DatabaseViewModel(h.Main, info.DatabaseId);
        Assert.Equal(ViewTypes.Board, again.ViewType);
    }

    [Fact]
    public void WindowGeometry_IsSaved_AndFittedToTheMonitorsThereAreNow()
    {
        using var h = new Harness();
        h.Main.ReportWindowGeometry(new WindowGeometry { X = 2200, Y = 120, Width = 1400, Height = 900, Maximized = true });
        h.Restart();
        var g = h.Main.SavedWindowGeometry!;
        Assert.True(g.Maximized);
        Assert.Equal(2200, g.X);

        // the second monitor (where the window was) is gone: the window comes back centred on the primary one
        var primary = new WindowGeometry.Area(0, 0, 1920, 1040);
        var fitted = g.FitInto([primary])!;
        Assert.InRange(fitted.X, 0, 1920 - fitted.Width);
        Assert.InRange(fitted.Y, 0, 1040 - fitted.Height);
        Assert.Equal(1400, fitted.Width);
        // still there: unchanged
        var both = g.FitInto([primary, new WindowGeometry.Area(1920, 0, 2560, 1400)])!;
        Assert.Equal((2200, 120), (both.X, both.Y));
        // bigger than the screen: shrunk to fit
        var huge = (g with { X = 0, Y = 0, Width = 5000, Height = 3000 }).FitInto([primary])!;
        Assert.Equal((1920, 1040), (huge.Width, huge.Height));
        Assert.Null(g.FitInto([]));
    }

    [Fact]
    public void ADamagedSessionFile_IsSetAside_AndTheAppStartsNormally()
    {
        using var h = new Harness();
        var file = h.Main.SessionPath;
        h.Main.Dispose();
        File.WriteAllText(file, "{ not json");
        h.Restart();
        Assert.NotEmpty(h.Main.Tabs);
        Assert.True(File.Exists(file + ".bad"));
    }
}
