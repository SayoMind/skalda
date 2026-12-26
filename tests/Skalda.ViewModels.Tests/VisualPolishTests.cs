using Skalda.Core;
using Skalda.Core.Editing;
using Skalda.Core.Theming;

namespace Skalda.ViewModels.Tests;

/// <summary>Page colours in the tab model, the transparency and paper switches, and the shared backdrop of sidebar branches.</summary>
public class VisualPolishTests
{
    [Fact]
    public void PageBackground_IsSaved_UndoableAndAdaptedForTheTab()
    {
        using var h = new Harness();
        h.Main.CreatePage();
        var tab = h.Main.SelectedTab!;
        Assert.Null(tab.Palette);
        Assert.False(tab.HasBackground);

        tab.SetBackgroundCommand.Execute("sage");
        Assert.Equal("sage", tab.Background);
        Assert.Equal("sage", h.Main.Workspace.Blocks.GetPageMeta(tab.PageId)!.Background);
        var light = tab.Palette!;
        Assert.True(Wcag.Contrast(light.Text, light.Background) >= Wcag.AaNormalText);

        h.Main.IsDarkTheme = true; // the window reports a dark theme: the tab's colours follow
        var dark = tab.Palette!;
        Assert.True(ColorSpace.ToOklch(dark.Background).L < 0.35);
        Assert.True(Wcag.Contrast(dark.Text, dark.Background) >= Wcag.AaNormalText);

        tab.SetBackgroundCommand.Execute("#3366CC");
        Assert.Equal("#3366CC", tab.Background);
        h.Main.UndoCommand.Execute(null);
        Assert.Equal("sage", tab.Background);

        tab.SetBackgroundCommand.Execute("default");
        Assert.Null(tab.Background);
        Assert.Null(h.Main.Workspace.Blocks.GetPageMeta(tab.PageId)!.Background);

        tab.SetBackgroundCommand.Execute("lavender");
        h.Restart();
        Assert.Equal("lavender", h.Main.Tabs.Single(t => t.PageId == tab.PageId).Background);
    }

    [Fact]
    public void DisableAllTransparency_TurnsOffTheMaterialControls_AndIsSaved()
    {
        using var h = new Harness();
        var s = h.Main.Settings;
        var appearanceChanges = 0;
        h.Main.AppearanceChanged += (_, _) => appearanceChanges++;
        Assert.True(s.TransparencyAllowed);
        Assert.True(s.BackdropHasTint);

        s.DisableAllTransparency = true;
        Assert.False(s.TransparencyAllowed);
        Assert.False(s.BackdropHasTint);
        Assert.NotEmpty(s.TransparencyNotice);
        Assert.True(h.Main.Appearance.DisableTransparency);
        Assert.True(appearanceChanges > 0);

        h.Restart();
        Assert.True(h.Main.Settings.DisableAllTransparency);
        h.Main.Settings.ResetAppearanceCommand.Execute(null);
        Assert.False(h.Main.Settings.DisableAllTransparency);
    }

    [Fact]
    public void PaperTexture_IsOffByDefault_AndCanBeTurnedOn()
    {
        using var h = new Harness();
        Assert.False(h.Main.Settings.PaperTexture);
        h.Main.Settings.PaperTexture = true;
        h.Restart();
        Assert.True(h.Main.Settings.PaperTexture);
        h.Main.Settings.PaperTexture = false;
        h.Restart();
        Assert.False(h.Main.Settings.PaperTexture);
    }

    [Fact]
    public void AnExpandedBranch_SharesOneBackdrop_FromItsTopRowToItsLastVisibleRow()
    {
        using var h = new Harness();
        var ws = h.Main.Workspace;
        var ed = h.Main.Editor;
        var board = Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), "Board");
        ed.Commit([board]);
        var a = Ops.CreatePage(board.Block.Id, "a", "A");
        var b = Ops.CreatePage(board.Block.Id, "b", "B");
        ed.Commit([a, b]);
        var a1 = Ops.CreatePage(a.Block.Id, "a", "A1");
        ed.Commit([a1]);
        h.Main.Sidebar.Refresh();

        var nBoard = h.Main.Sidebar.Find(board.Block.Id)!;
        var nA = h.Main.Sidebar.Find(a.Block.Id)!;
        var nB = h.Main.Sidebar.Find(b.Block.Id)!;
        var nA1 = h.Main.Sidebar.Find(a1.Block.Id)!;
        Assert.Equal(TreeGroupPosition.None, nBoard.GroupPosition);

        nBoard.IsExpanded = true;
        Assert.Equal(TreeGroupPosition.Top, nBoard.GroupPosition);
        Assert.Equal(TreeGroupPosition.Middle, nA.GroupPosition);
        Assert.Equal(TreeGroupPosition.Bottom, nB.GroupPosition);
        Assert.Equal(TreeGroupPosition.None, nA1.GroupPosition); // inside a collapsed sub-page: not on screen

        nA.IsExpanded = true; // a deeper level joins the same plate, no box of its own
        Assert.Equal(TreeGroupPosition.Middle, nA.GroupPosition);
        Assert.Equal(TreeGroupPosition.Middle, nA1.GroupPosition);
        Assert.Equal(TreeGroupPosition.Bottom, nB.GroupPosition);

        nBoard.IsExpanded = false; // collapsing: the plate disappears
        Assert.Equal(TreeGroupPosition.None, nBoard.GroupPosition);
        Assert.Equal(TreeGroupPosition.None, nA.GroupPosition);
        Assert.Equal(TreeGroupPosition.None, nA1.GroupPosition);
    }

    [Fact]
    public void CompactRailPages_TracksRootPages_Depth_AndActiveDescendant()
    {
        using var h = new Harness();
        var ws = h.Main.Workspace;
        var ed = h.Main.Editor;
        var folder = Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), "Folder", "📁");
        ed.Commit([folder]);
        var child = Ops.CreatePage(folder.Block.Id, "a", "Child", "📝");
        ed.Commit([child]);
        h.Main.Sidebar.Refresh();

        var nFolder = h.Main.Sidebar.Find(folder.Block.Id)!;
        var nChild = h.Main.Sidebar.Find(child.Block.Id)!;
        Assert.Equal(0, nFolder.Depth);
        Assert.Equal(1, nChild.Depth);
        Assert.True(nFolder.HasEmojiIcon);
        Assert.Contains(nFolder, h.Main.Sidebar.CompactRailPages);
        Assert.DoesNotContain(nChild, h.Main.Sidebar.CompactRailPages);

        // Selecting a nested child shows it right beneath its root parent in CompactRailPages and marks HasActiveDescendant
        h.Main.OpenPage(child.Block.Id);
        Assert.True(nChild.IsActive);
        Assert.True(nFolder.HasActiveDescendant);
        var folderIdx = h.Main.Sidebar.CompactRailPages.IndexOf(nFolder);
        var childIdx = h.Main.Sidebar.CompactRailPages.IndexOf(nChild);
        Assert.Equal(folderIdx + 1, childIdx);
    }

    [Fact]
    public void SeedWelcome_IsIdempotent_NeverCreatesDuplicateRootWelcomePages()
    {
        using var h = new Harness();
        var first = VaultLauncher.SeedWelcome(h.Main.Workspace);
        var second = VaultLauncher.SeedWelcome(h.Main.Workspace);
        Assert.Equal(first, second);
        var rootWelcomes = h.Main.Workspace.Blocks.GetPageTree()
            .Where(p => p.ParentPageId is null && p.Title == Skalda.Core.Localization.L.T("welcome.page"))
            .ToList();
        Assert.Single(rootWelcomes);
    }
}
