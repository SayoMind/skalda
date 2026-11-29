using Skalda.ViewModels.Layout;

namespace Skalda.ViewModels.Tests;

/// <summary>The shrinking cascade of the database header: search, labels, view overflow, tools menu — and never wider than the space.</summary>
public class DatabaseToolbarLayoutTests
{
    // Six views (table, board, calendar, gallery, list, timeline), four tools with labels, "New".
    private static DatabaseToolbarInput Input(int selected = 0, bool searchOpen = false, bool readOnly = false) => new(
        TabWidths: [90, 84, 104, 92, 72, 100], SelectedTab: selected, AddViewWidth: readOnly ? 0 : 32, MoreWidth: 48,
        SearchExpandedWidth: 200, SearchCollapsedWidth: 32, SearchForcedOpen: searchOpen,
        ToolFullWidths: [80, 76, 82, 106], ToolIconWidth: 32, ActionsMenuWidth: 32, NewWidth: readOnly ? 0 : 60);

    private static double Full => Input().TabWidths.Sum() + 5 * 4 + 4 + 32 + 12 + 200 + 80 + 76 + 82 + 106 + 60 + 5 * 4;

    [Fact]
    public void WideWindow_ShowsEverythingAtFullSize()
    {
        var s = DatabaseToolbarLayout.Compute(Input(), 2000);
        Assert.Equal(0, s.Level);
        Assert.False(s.SearchCollapsed);
        Assert.False(s.ToolLabelsHidden);
        Assert.False(s.ToolsInMenu);
        Assert.Equal(6, s.VisibleTabs.Count);
        Assert.Empty(s.OverflowTabs);
        Assert.Equal(Full, s.RequiredWidth, 3);
    }

    [Fact]
    public void FirstTheSearchFoldsIntoTheMagnifier()
    {
        var s = DatabaseToolbarLayout.Compute(Input(), Full - 10);
        Assert.Equal(1, s.Level);
        Assert.True(s.SearchCollapsed);
        Assert.False(s.ToolLabelsHidden);
        Assert.Equal(6, s.VisibleTabs.Count);
    }

    [Fact]
    public void ThenTheToolsLoseTheirLabels()
    {
        var s = DatabaseToolbarLayout.Compute(Input(), Full - 200);
        Assert.Equal(2, s.Level);
        Assert.True(s.SearchCollapsed);
        Assert.True(s.ToolLabelsHidden);
        Assert.False(s.ToolsInMenu);
        Assert.Empty(s.OverflowTabs);
    }

    [Fact]
    public void ThenViewTabsMoveIntoTheMoreMenu_InOrder()
    {
        var s = DatabaseToolbarLayout.Compute(Input(), 560);
        Assert.Equal(3, s.Level);
        Assert.True(s.HasOverflow);
        Assert.False(s.ToolsInMenu);
        Assert.Equal(Enumerable.Range(0, s.VisibleTabs.Count), s.VisibleTabs);
        Assert.Equal(Enumerable.Range(s.VisibleTabs.Count, 6 - s.VisibleTabs.Count), s.OverflowTabs);
        Assert.True(s.RequiredWidth <= 560);
    }

    [Fact]
    public void ASelectedHiddenView_TakesTheLastVisibleSlot()
    {
        var s = DatabaseToolbarLayout.Compute(Input(selected: 5), 560);
        Assert.Contains(5, s.VisibleTabs);
        Assert.Equal(5, s.VisibleTabs[^1]);
        Assert.DoesNotContain(5, s.OverflowTabs);
        Assert.Equal(6, s.VisibleTabs.Count + s.OverflowTabs.Count);
        Assert.True(s.RequiredWidth <= 560);
    }

    [Fact]
    public void VeryNarrow_FoldsTheToolsIntoOneMenu()
    {
        var s = DatabaseToolbarLayout.Compute(Input(), 360);
        Assert.Equal(4, s.Level);
        Assert.True(s.ToolsInMenu);
        Assert.True(s.HasOverflow);
        Assert.NotEmpty(s.VisibleTabs);
        Assert.True(s.RequiredWidth <= 360);
    }

    [Fact]
    public void AColumnTooNarrowForOneLine_PutsTheToolsOnASecondLine()
    {
        var s = DatabaseToolbarLayout.Compute(Input(), 200);
        Assert.Equal(5, s.Level);
        Assert.True(s.Wrapped);
        Assert.True(s.SearchCollapsed);
        Assert.True(s.RequiredWidth <= 200, $"each line fits ({s.RequiredWidth})");
        Assert.Contains(0, s.VisibleTabs);
        Assert.Equal(6, s.VisibleTabs.Count + s.OverflowTabs.Count);
    }

    [Fact]
    public void OnTheSecondLine_IconToolsAreKeptWhenTheyFit()
    {
        var s = DatabaseToolbarLayout.Compute(Input(), 280);
        Assert.True(s.Wrapped);
        Assert.False(s.ToolsInMenu); // 32 + 4×32 + New = 240 fits a 280 line
        var tight = DatabaseToolbarLayout.Compute(Input(), 200);
        Assert.True(tight.ToolsInMenu);
    }

    [Fact]
    public void AnOpenSearchStaysExpanded_AndPushesTheRestFurther()
    {
        var closed = DatabaseToolbarLayout.Compute(Input(), 700);
        var open = DatabaseToolbarLayout.Compute(Input(searchOpen: true), 700);
        Assert.True(closed.SearchCollapsed);
        Assert.False(open.SearchCollapsed);
        Assert.True(open.Level >= closed.Level);
        Assert.True(open.RequiredWidth <= 700);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(5)]
    public void AtEveryWidth_ItFits_AndEveryViewIsReachable(int selected)
    {
        for (var w = 190; w <= 1400; w += 7)
        {
            var s = DatabaseToolbarLayout.Compute(Input(selected), w);
            Assert.True(s.RequiredWidth <= w, $"fits at {w} ({s.RequiredWidth})");
            Assert.Contains(selected, s.VisibleTabs);
            Assert.Equal(Enumerable.Range(0, 6), s.VisibleTabs.Concat(s.OverflowTabs).Order());
        }
    }

    [Fact]
    public void LevelsOnlyGrowAsTheWindowShrinks()
    {
        var last = -1;
        for (var w = 1400; w >= 190; w -= 5)
        {
            var level = DatabaseToolbarLayout.Compute(Input(), w).Level;
            Assert.True(level >= last, $"level at {w}");
            last = level;
        }
    }

    [Fact]
    public void ReadOnlyDatabase_HasNoAddOrNewButtons()
    {
        var s = DatabaseToolbarLayout.Compute(Input(readOnly: true), 2000);
        Assert.Equal(Full - 32 - 4 - 60 - 4, s.RequiredWidth, 3);
    }
}
