using Skalda.Core.Editing;
using Skalda.Core.Model;

namespace Skalda.ViewModels.Tests;

public class ShellTests
{
    [Fact]
    public void NewVault_IsSeeded_AndWelcomePageOpens()
    {
        using var h = new Harness();
        var root = Assert.Single(h.Main.Sidebar.Pages);
        Assert.Equal("Getting started", root.Title);
        Assert.Equal("👋", root.DisplayIcon);
        Assert.Equal("Ideas", Assert.Single(root.Children).Title);
        Assert.Equal("Getting started", h.Main.SelectedTab!.Title);
        Assert.Contains(h.Main.SelectedTab.Editor.Blocks, b => b.IsTodo && !b.Checked);
        Assert.False(h.Main.UndoCommand.CanExecute(null)); // the seed is not undoable
        Assert.StartsWith("Local storage ready", h.Main.StorageStatus);
        Assert.Equal(h.VaultDir, h.Settings.LastVault);
    }

    [Fact]
    public void CreatePage_OpensTab_AppearsInTree_TitleCommitIsUndoable()
    {
        using var h = new Harness();
        h.Main.NewPageCommand.Execute(null);
        var tab = h.Main.SelectedTab!;
        Assert.Equal("Untitled", tab.DisplayTitle);
        Assert.Equal(2, h.Main.Sidebar.Pages.Count);
        Assert.True(h.Main.Sidebar.Find(tab.PageId)!.IsActive);

        tab.Title = "  Roadmap ";
        tab.CommitTitle();
        Assert.Equal("Roadmap", tab.Title);
        Assert.Equal("Roadmap", h.Main.Sidebar.Find(tab.PageId)!.Title);

        h.Main.UndoCommand.Execute(null);
        Assert.Equal("", tab.Title);
        h.Main.UndoCommand.Execute(null); // undo creation: the tab closes
        Assert.DoesNotContain(h.Main.Tabs, t => t.PageId == tab.PageId);
        Assert.Single(h.Main.Sidebar.Pages);
        h.Main.RedoCommand.Execute(null);
        Assert.Equal(2, h.Main.Sidebar.Pages.Count);
    }

    [Fact]
    public void Subpages_RevealParent_AndTreeKeepsNodeInstances()
    {
        using var h = new Harness();
        var welcome = h.Main.Sidebar.Pages[0];
        welcome.IsExpanded = false;
        var child = h.Main.CreatePage(welcome.Id);

        Assert.True(welcome.IsExpanded);
        Assert.Equal(["Ideas", "Untitled"], welcome.Children.Select(c => c.DisplayTitle));
        var node = h.Main.Sidebar.Find(child)!;
        h.Main.SelectedTab!.Title = "Child";
        h.Main.SelectedTab.CommitTitle();
        Assert.Same(node, h.Main.Sidebar.Find(child)); // reconciled in place, not rebuilt
        // the breadcrumbs show the ancestors only (the page's own name is on its tab and in its title)
        Assert.Equal(["Getting started"], h.Main.SelectedTab.Breadcrumbs.Select(b => b.Title));
    }

    [Fact]
    public void DragAndDrop_ReordersNestsAndRejectsCycles()
    {
        using var h = new Harness();
        var a = h.Main.CreatePage();
        var b = h.Main.CreatePage();
        var welcome = h.Main.Sidebar.Pages[0].Id;
        Rename(h, a, "A");
        Rename(h, b, "B");
        Assert.Equal(["Getting started", "A", "B"], h.Main.Sidebar.Pages.Select(p => p.Title));

        Assert.True(h.Main.Sidebar.Move(b, welcome, DropPosition.Before));
        Assert.Equal(["B", "Getting started", "A"], h.Main.Sidebar.Pages.Select(p => p.Title));

        Assert.True(h.Main.Sidebar.Move(a, b, DropPosition.Inside));
        var bNode = h.Main.Sidebar.Find(b)!;
        Assert.True(bNode.IsExpanded);
        Assert.Equal("A", Assert.Single(bNode.Children).Title);

        Assert.False(h.Main.Sidebar.Move(b, a, DropPosition.Inside)); // into own child
        Assert.NotNull(h.Main.ErrorMessage);
        Assert.Equal(["B", "Getting started"], h.Main.Sidebar.Pages.Select(p => p.Title));

        Assert.True(h.Main.Sidebar.Move(a, welcome, DropPosition.After));
        Assert.Equal(["B", "Getting started", "A"], h.Main.Sidebar.Pages.Select(p => p.Title));
        Assert.Empty(bNode.Children);

        h.Main.UndoCommand.Execute(null);
        Assert.Equal("A", Assert.Single(bNode.Children).Title);
    }

    [Fact]
    public void Favorites_ToggleFromTreeAndHeader()
    {
        using var h = new Harness();
        var a = h.Main.CreatePage();
        Assert.False(h.Main.Sidebar.HasFavorites);
        h.Main.Sidebar.Find(a)!.ToggleFavoriteCommand.Execute(null);
        h.Main.Sidebar.Pages[0].ToggleFavoriteCommand.Execute(null);

        Assert.True(h.Main.Sidebar.HasFavorites);
        Assert.Equal([a, h.Main.Sidebar.Pages[0].Id], h.Main.Sidebar.Favorites.Select(f => f.Id));
        Assert.True(h.Main.SelectedTab!.IsFavorite);

        h.Main.SelectedTab.ToggleFavoriteCommand.Execute(null);
        Assert.Single(h.Main.Sidebar.Favorites);
    }

    [Fact]
    public void PageHeader_IconCoverLayoutOptions()
    {
        using var h = new Harness();
        h.Main.CreatePage();
        var tab = h.Main.SelectedTab!;

        tab.SetIconCommand.Execute("🚀");
        Assert.Equal("🚀", tab.DisplayIcon);
        Assert.Equal("🚀", h.Main.Sidebar.Find(tab.PageId)!.DisplayIcon);
        tab.RandomIconCommand.Execute(null);
        Assert.Contains(tab.Icon, PageTabViewModel.Emojis);
        tab.RemoveIconCommand.Execute(null);
        Assert.False(tab.HasIcon);

        tab.AddCoverCommand.Execute(null);
        Assert.StartsWith("cover:", tab.Cover);
        var before = tab.Cover;
        tab.NextCoverCommand.Execute(null);
        Assert.NotEqual(before, tab.Cover);
        tab.RemoveCoverCommand.Execute(null);
        Assert.False(tab.HasCover);

        tab.ToggleFullWidthCommand.Execute(null);
        tab.ToggleSmallTextCommand.Execute(null);
        tab.SetFontCommand.Execute("serif");
        tab.SetFontCommand.Execute("comic"); // ignored
        tab.ToggleLockCommand.Execute(null);
        Assert.Equal((true, true, "serif", true), (tab.FullWidth, tab.SmallText, tab.Font, tab.Locked));

        h.Main.UndoCommand.Execute(null);
        Assert.False(tab.Locked);
    }

    [Fact]
    public void DeletePage_ClosesTab_TrashRestoresAndReopens()
    {
        using var h = new Harness();
        var a = h.Main.CreatePage();
        Rename(h, a, "Doomed");
        h.Main.SelectedTab!.DeleteCommand.Execute(null);

        Assert.DoesNotContain(h.Main.Tabs, t => t.PageId == a);
        Assert.Null(h.Main.Sidebar.Find(a));

        h.Main.Trash.OpenCommand.Execute(null);
        var item = Assert.Single(h.Main.Trash.Items);
        Assert.Equal(("Doomed", "Workspace", "just now"), (item.Title, item.Location, item.DeletedText));

        h.Main.Trash.Filter = "zzz";
        Assert.True(h.Main.Trash.IsEmpty);
        h.Main.Trash.Filter = "doo";
        h.Main.Trash.RestoreCommand.Execute(h.Main.Trash.Items[0]);

        Assert.True(h.Main.Trash.IsEmpty);
        Assert.Equal(a, h.Main.SelectedTab!.PageId);
        Assert.NotNull(h.Main.Sidebar.Find(a));
    }

    [Fact]
    public async Task Purge_AsksForConfirmation()
    {
        using var h = new Harness();
        var a = h.Main.CreatePage();
        h.Main.DeletePage(a);
        h.Main.Trash.IsOpen = true;

        h.Dialogs.ConfirmResult = false;
        await h.Main.Trash.DeleteForeverCommand.ExecuteAsync(h.Main.Trash.Items[0]);
        Assert.Single(h.Main.Trash.Items);

        h.Dialogs.ConfirmResult = true;
        Assert.True(h.Main.Trash.EmptyTrashCommand.CanExecute(null));
        await h.Main.Trash.EmptyTrashCommand.ExecuteAsync(null);
        Assert.False(h.Main.Trash.EmptyTrashCommand.CanExecute(null));
        Assert.Empty(h.Main.Trash.Items);
        Assert.Null(h.Main.Workspace.Blocks.Get(a, includeDeleted: true));
        Assert.Equal(["Delete forever?", "Empty trash?"], h.Dialogs.Confirmations);
        Assert.False(h.Main.UndoCommand.CanExecute(null)); // purge clears history
    }

    [Fact]
    public async Task RenameViaPrompt()
    {
        using var h = new Harness();
        var welcome = h.Main.Sidebar.Pages[0];
        h.Dialogs.PromptResult = " Start here ";
        await welcome.RenameCommand.ExecuteAsync(null);
        Assert.Equal("Start here", h.Main.Sidebar.Pages[0].Title);
        Assert.Equal("Start here", h.Main.SelectedTab!.Title);

        h.Dialogs.PromptResult = null; // cancelled
        await welcome.RenameCommand.ExecuteAsync(null);
        Assert.Equal("Start here", h.Main.Sidebar.Pages[0].Title);
    }

    [Fact]
    public void Search_ResultsSnippetsRecentAndOpen()
    {
        using var h = new Harness();
        var a = h.Main.CreatePage();
        Rename(h, a, "Quarterly plan");
        var tab = h.Main.SelectedTab!;
        h.Main.Editor.Commit(Ops.Paragraph(a, "V", "Budget review with the finance team"));

        h.Main.Search.OpenCommand.Execute(null);
        Assert.True(h.Main.Search.IsOpen);
        Assert.Equal("Recent", h.Main.Search.Heading);
        Assert.Equal(a, h.Main.Search.Results[0].PageId); // most recently opened first

        h.Main.Search.Query = "financ";
        var hit = Assert.Single(h.Main.Search.Results);
        Assert.Equal("Quarterly plan", hit.Title);
        Assert.Contains(hit.Snippet, r => r.IsMatch && r.Text == "finance");

        h.Main.Search.Query = "nothing-matches-this";
        Assert.True(h.Main.Search.HasNoResults);

        h.Main.Search.Query = "getting";
        h.Main.Search.AcceptCommand.Execute(null);
        Assert.False(h.Main.Search.IsOpen);
        Assert.Equal("Getting started", h.Main.SelectedTab!.Title);
        Assert.NotSame(tab, h.Main.SelectedTab);
    }

    [Fact]
    public void Tabs_CloseSelectNeighbourAndCycle()
    {
        using var h = new Harness();
        var welcome = h.Main.SelectedTab!;
        h.Main.CreatePage();
        var second = h.Main.SelectedTab!;
        h.Main.OpenPage(welcome.PageId);
        Assert.Same(welcome, h.Main.SelectedTab); // existing tab reused
        Assert.Equal(2, h.Main.Tabs.Count);

        h.Main.SelectTabByOffset(1);
        Assert.Same(second, h.Main.SelectedTab);
        h.Main.SelectTabByOffset(1);
        Assert.Same(welcome, h.Main.SelectedTab);

        h.Main.CloseTabCommand.Execute(welcome);
        Assert.Same(second, h.Main.SelectedTab);
        h.Main.CloseTabCommand.Execute(null);
        Assert.True(h.Main.HasNoTabs);
    }

    [Fact]
    public void Restart_RestoresTabsExpansionThemeAndSidebar()
    {
        using var h = new Harness();
        var a = h.Main.CreatePage();
        Rename(h, a, "Kept");
        var welcome = h.Main.Sidebar.Pages[0];
        welcome.IsExpanded = true;
        h.Main.SetThemeCommand.Execute(AppSettings.ThemeDark);
        h.Main.ToggleSidebarCommand.Execute(null);
        h.Main.SidebarWidth = 9999;
        Assert.Equal(MainViewModel.MaxSidebarWidth, h.Main.SidebarWidth);

        h.Restart();

        Assert.Equal(["Getting started", "Kept"], h.Main.Tabs.Select(t => t.Title));
        Assert.Equal("Kept", h.Main.SelectedTab!.Title);
        Assert.True(h.Main.Sidebar.Pages[0].IsExpanded);
        Assert.Equal(AppSettings.ThemeDark, h.Main.Theme);
        Assert.False(h.Main.IsSidebarOpen);
        Assert.Equal(MainViewModel.MaxSidebarWidth, h.Main.SidebarWidth);
        Assert.Single(h.Settings.RecentVaults);
    }

    [Fact]
    public async Task OpenVault_RequestsSwitch_AndRejectsNonEmptyNonVaultFolders()
    {
        using var h = new Harness();
        string? requested = null;
        h.Main.VaultSwitchRequested += (_, p) => requested = p;

        var junk = Path.Combine(h.Root, "junk");
        Directory.CreateDirectory(junk);
        File.WriteAllText(Path.Combine(junk, "x.txt"), "x");
        h.Dialogs.FolderResult = junk;
        await h.Main.OpenVaultCommand.ExecuteAsync(null);
        Assert.Null(requested);
        Assert.NotNull(h.Main.ErrorMessage);

        h.Dialogs.FolderResult = Path.Combine(h.Root, "second");
        await h.Main.OpenVaultCommand.ExecuteAsync(null);
        Assert.Equal(Path.Combine(h.Root, "second"), requested);

        requested = null;
        h.Main.SwitchVaultCommand.Execute(h.VaultDir); // already open
        Assert.Null(requested);
    }

    [Fact]
    public void DatabasePage_ShowsItsRows_AndIsNotExpandedInTree()
    {
        using var h = new Harness();
        var db = h.Main.Workspace.Databases.CreateDatabase(h.Main.Editor, null, h.Main.Workspace.Blocks.KeyAtEnd(null), "Tasks");
        h.Main.Workspace.Databases.CreateRow(h.Main.Editor, db.DatabaseId, "Row 1");
        var node = h.Main.Sidebar.Find(db.DatabaseId)!;
        Assert.True(node.IsDatabase);
        Assert.Empty(node.Children);
        h.Main.OpenPage(db.DatabaseId);
        Assert.True(h.Main.SelectedTab!.IsDatabase);
        Assert.Equal(["Row 1"], h.Main.SelectedTab.Database!.Rows.Select(r => r.Title));
    }

    [Fact]
    public void Settings_CorruptFileFallsBackToDefaults_AndLaunchOptionsParse()
    {
        var dir = Path.Combine(Path.GetTempPath(), "skalda-vm-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = SettingsStore.InDirectory(dir);
            File.WriteAllText(store.Path, "{ not json");
            Assert.Equal(AppSettings.ThemeSystem, store.Load().Theme);
            Assert.True(File.Exists(store.Path + ".bad"));
        }
        finally { Directory.Delete(dir, true); }

        var o = LaunchOptions.Parse(["--vault", "C:\\v", "--settings-dir", "C:\\s"]);
        Assert.Equal(("C:\\v", "C:\\s"), (o.VaultPath, o.SettingsDir));
        Assert.Equal("C:\\v", VaultLauncher.ChooseVaultPath(o, new AppSettings()).TrimEnd('\\'));
        Assert.Equal("D:\\default", VaultLauncher.ChooseVaultPath(new LaunchOptions(null, null), new AppSettings { LastVault = "Z:\\missing" }, "D:\\default"));
    }

    private static void Rename(Harness h, string pageId, string title)
    {
        h.Main.OpenPage(pageId);
        h.Main.SelectedTab!.Title = title;
        h.Main.SelectedTab.CommitTitle();
    }
}
