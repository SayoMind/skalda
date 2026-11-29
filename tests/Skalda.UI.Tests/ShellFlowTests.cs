using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace Skalda.UI.Tests;

// Note: collapsed WinUI elements are absent from the UIA tree, so "hidden" is checked as "not found".
[Collection("UI")]
public class ShellFlowTests
{
    private static string TitleText(AppSession s) => s.Find("PageTitleBox")?.AsTextBox().Text ?? "<none>";

    /// <summary>Clicks "+ New page", types a title and presses Enter.</summary>
    private static void CreatePage(AppSession s, string title)
    {
        var tabsBefore = s.ById("PageTabs").FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.TabItem)).Length;
        s.ById("NewPageButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() =>
                s.ById("PageTabs").FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.TabItem)).Length == tabsBefore + 1
                && TitleText(s) == ""
                && s.Find("PageTitleBox")!.Properties.HasKeyboardFocus.ValueOrDefault),
            "a new page opens in a new tab with an empty, focused title");
        Kbd.Type(title);
        Kbd.Type(VirtualKeyShort.RETURN);
        Wait.UntilInputIsProcessed();
        Assert.True(AppSession.WaitUntil(() => s.TreeHas(title)), $"'{title}' should appear in the sidebar");
    }

    [Fact]
    public void NewPage_TitleShowsInTabAndTree()
    {
        using var s = new AppSession();
        CreatePage(s, "Roadmap");
        Assert.NotNull(s.ByName("Roadmap", s.ById("PageTabs")));
        // a root page has no breadcrumbs: its name is on the tab and in the title, not a third time above the title
        Assert.True(AppSession.WaitUntil(() => s.ById("PageTitleBox").AsTextBox().Text == "Roadmap"), "the title");
        Assert.Null(s.ById("PageTabs").FindFirstDescendant(cf => cf.ByAutomationId("Breadcrumbs"))?.FindFirstDescendant(cf => cf.ByName("Roadmap")));
    }

    [Fact]
    public void PagesAndOpenTabs_PersistAcrossRestart()
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        try
        {
            using (var s = new AppSession(root))
            {
                CreatePage(s, "Persisted page");
            }
            using (var s = new AppSession(root))
            {
                Assert.True(AppSession.WaitUntil(() => s.TreeHas("Persisted page")));
                Assert.NotNull(s.ByName("Persisted page", s.ById("PageTabs")));
                Assert.NotNull(s.ByName("Getting started", s.ById("PageTabs")));
                Assert.True(AppSession.WaitUntil(() => TitleText(s) == "Persisted page"), "the last active tab is restored");
            }
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Search_CtrlP_FindsContent_EnterOpensPage()
    {
        using var s = new AppSession();
        CreatePage(s, "Scratch");
        s.Shortcut(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_P);
        Assert.True(AppSession.WaitUntil(() => s.Find("SearchBox")?.Properties.HasKeyboardFocus.ValueOrDefault == true), "search box gets focus");

        Kbd.Type("reorder");
        Assert.True(AppSession.WaitUntil(() => s.Find("SearchResults") is { } r && s.TryByName("Getting started", r, TimeSpan.Zero) is not null),
            "content search finds the welcome page");
        Kbd.Type(VirtualKeyShort.RETURN);

        Assert.True(AppSession.WaitUntil(() => s.Find("SearchOverlay") is null), "overlay closes");
        Assert.True(AppSession.WaitUntil(() => TitleText(s) == "Getting started"));
    }

    [Fact]
    public void Search_Escape_Closes()
    {
        using var s = new AppSession();
        s.ById("SidebarSearchButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("SearchBox")?.Properties.HasKeyboardFocus.ValueOrDefault == true));
        Kbd.Type("zzzz-no-such-text");
        Assert.NotNull(s.ById("SearchNoResults"));
        Kbd.Type(VirtualKeyShort.ESCAPE);
        Assert.True(AppSession.WaitUntil(() => s.Find("SearchOverlay") is null));
    }

    [Fact]
    public void DeletePage_ThenRestoreFromTrash()
    {
        using var s = new AppSession();
        CreatePage(s, "Temporary");

        s.ById("PageMenuButton").AsButton().Invoke();
        s.ByName("Move to trash").AsMenuItem().Invoke();
        Assert.True(AppSession.WaitUntil(() => !s.TreeHas("Temporary")), "page leaves the tree");

        s.ById("TrashButton").AsButton().Invoke();
        var list = s.ById("TrashList");
        var item = s.ByName("Temporary", list);
        item.FindFirstDescendant(cf => cf.ByName("Restore"))!.AsButton().Invoke();

        Assert.True(AppSession.WaitUntil(() => s.TreeHas("Temporary")), "page is back in the tree");
        Assert.True(AppSession.WaitUntil(() => TitleText(s) == "Temporary"), "restored page opens");
        s.ById("CloseTrashButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("TrashPanel") is null));
    }

    [Fact]
    public void UndoRedo_ButtonsRevertPageCreation()
    {
        using var s = new AppSession();
        CreatePage(s, "Undo me");

        var undo = s.ById("UndoButton").AsButton();
        undo.Invoke(); // the first block that Enter in the title created
        Assert.True(AppSession.WaitUntil(() => s.TreeHas("Undo me")));
        undo.Invoke(); // title
        Assert.True(AppSession.WaitUntil(() => s.TreeHas("Untitled")));
        undo.Invoke(); // creation
        Assert.True(AppSession.WaitUntil(() => !s.TreeHas("Undo me") && !s.TreeHas("Untitled")));

        var redo = s.ById("RedoButton").AsButton();
        redo.Invoke();
        Assert.True(AppSession.WaitUntil(() => s.TreeHas("Untitled")));
        redo.Invoke();
        Assert.True(AppSession.WaitUntil(() => s.TreeHas("Undo me")));
        redo.Invoke(); // the first block again
    }

    [Fact]
    public void Sidebar_TogglesWithShortcutAndButton()
    {
        using var s = new AppSession();
        s.Tree();
        s.ById("PageMenuButton").Focus(); // focus outside any text box
        s.Shortcut(VirtualKeyShort.CONTROL, VirtualKeyShort.OEM_5); // Ctrl+\
        Assert.True(AppSession.WaitUntil(() => s.Find("NewPageButton") is null), "sidebar hides");
        s.ById("SidebarToggleButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("NewPageButton") is not null), "sidebar shows again");
    }

    [Fact]
    public void PageHeader_AddCoverAndIcon()
    {
        using var s = new AppSession();
        CreatePage(s, "Decorated");
        Assert.Equal("plate=quiet", s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault);
        Assert.Null(s.Find("PageIconButton"));

        s.ById("AddCoverButton").AsButton().Invoke(); // opens the unified appearance picker scrolled to cover
        var grads = Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_gradients")))!;
        if (grads.Patterns.SelectionItem.IsSupported) grads.Patterns.SelectionItem.Pattern.Select(); else grads.Click();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverGradient")))!.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault == "plate=cover"), "cover appears");
        s.ById("AddIconButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("PageIconButton") is not null), "icon appears");
        Assert.True(AppSession.WaitUntil(() => s.Find("AddIconButton") is null && s.Find("AddCoverButton") is null));

        s.ById("PageColorButton").AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("RemoveCoverButton")))!.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault == "plate=quiet"), "cover removed");
    }

    [Fact]
    public void Tabs_CloseWithCtrlW_ShowsEmptyState()
    {
        using var s = new AppSession();
        s.ById("PageMenuButton").Focus();
        s.Shortcut(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_W);
        Assert.True(AppSession.WaitUntil(() => s.Find("NoTabsText") is not null), "empty state shows");
        s.Tree().FindFirstDescendant(cf => cf.ByName("Getting started"))!.Click();
        Assert.True(AppSession.WaitUntil(() => TitleText(s) == "Getting started"), "clicking a page in the tree opens it");
    }
}
