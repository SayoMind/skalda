using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace Skalda.UI.Tests;

/// <summary>Databases, templates, covers and example pages created through the real window.</summary>
[Collection("UI")]
public class ContentFlowUiTests
{
    private static AutomationElement? SelectedViewTab(AppSession s) =>
        s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("ViewTab")).FirstOrDefault(e => e.Properties.ItemStatus.ValueOrDefault == "selected");

    [Fact]
    public void SidebarNewMenu_CreatesABoardDatabase_AndViewsCanBeAdded()
    {
        using var s = new AppSession();
        s.ById("NewMenuButton").AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("NewMenu_Database")))!.AsMenuItem().Expand();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("NewMenu_board")))!.AsMenuItem().Invoke();
        Assert.True(AppSession.WaitUntil(() => SelectedViewTab(s)?.Name == "Board"), "the new database opens on its board view");

        s.ById("AddViewButton").AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByControlType(ControlType.MenuItem).And(cf.ByName("Calendar"))))!.AsMenuItem().Invoke();
        Assert.True(AppSession.WaitUntil(() => SelectedViewTab(s)?.Name == "Calendar"), "the added view is selected");
        Assert.Equal(2, s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("ViewTab")).Length);
    }

    [Fact]
    public void TemplateGallery_CreatesTheTaskTracker()
    {
        using var s = new AppSession();
        s.ById("TemplatesButton").AsButton().Invoke();
        var item = Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("Template_tasks")))!;
        item.Patterns.SelectionItem.Pattern.Select();
        Assert.True(AppSession.WaitUntil(() => s.ById("PrimaryButton").IsEnabled));
        s.ById("PrimaryButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.TreeHas("Task tracker")), "the template appears in the sidebar");
        // Views that do not fit the header are in its "+N" menu: count both.
        Assert.True(AppSession.WaitUntil(() => s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("ViewTab")).Length
            + (s.Find("ViewOverflowButton") is { } more ? int.Parse(more.Name.Split(' ')[0]) : 0) >= 6), "it has its views");
    }

    [Fact]
    public void NewVault_WithExamples_ShowsTheExamplesSection()
    {
        using var s = new AppSession(extraArgs: ["--demo"]);
        Assert.True(AppSession.WaitUntil(() => s.TreeHas("Skalda examples")), "the examples are in the sidebar");
    }

    [Fact]
    public void CoverPicker_AppliesAColorCover()
    {
        using var s = new AppSession();
        s.ById("NewPageButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("AddCoverButton") is not null, 5));
        s.ById("AddCoverButton").AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_landscapes")))!.AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverPreset_karelia-autumn")))!.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault == "plate=cover"), "the cover is shown");
    }
}
