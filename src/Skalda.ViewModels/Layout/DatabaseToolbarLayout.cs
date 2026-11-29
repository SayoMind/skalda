namespace Skalda.ViewModels.Layout;

/// <summary>
/// The widths (DIPs) of every part of a database header, measured by the view in each of its forms. Spacing is the gap
/// between neighbouring controls; GroupGap separates the view tabs from the tools on the right.
/// </summary>
public sealed record DatabaseToolbarInput(
    IReadOnlyList<double> TabWidths,
    int SelectedTab,
    double AddViewWidth,
    double MoreWidth,
    double SearchExpandedWidth,
    double SearchCollapsedWidth,
    bool SearchForcedOpen,
    IReadOnlyList<double> ToolFullWidths,
    double ToolIconWidth,
    double ActionsMenuWidth,
    double NewWidth,
    double Spacing = 4,
    double GroupGap = 12);

/// <summary>Which form each part of the header takes at a given width.</summary>
public sealed record DatabaseToolbarState(
    int Level,
    bool SearchCollapsed,
    bool ToolLabelsHidden,
    bool ToolsInMenu,
    IReadOnlyList<int> VisibleTabs,
    IReadOnlyList<int> OverflowTabs,
    double RequiredWidth,
    /// <summary>The tools sit on a second line under the view tabs (only in very narrow places such as a column).</summary>
    bool Wrapped = false)
{
    public bool HasOverflow => OverflowTabs.Count > 0;
}

/// <summary>
/// The shrinking cascade of the database header. Nothing is ever clipped, overlapped or scrolled: as the width drops,
/// (1) the search box folds into a 32×32 magnifier, (2) the tool buttons lose their labels, (3) the view tabs that do not
/// fit move into a "More (+N)" menu (the selected view always stays visible), (4) the tool buttons fold into one "…" menu,
/// (5) in a very narrow place (an inline database in a column) the tools take a second line under the tabs.
/// Pure arithmetic, so it is unit-tested without a window.
/// </summary>
public static class DatabaseToolbarLayout
{
    public static DatabaseToolbarState Compute(DatabaseToolbarInput input, double available)
    {
        var all = Enumerable.Range(0, input.TabWidths.Count).ToList();
        var allTabs = TabsWidth(input, all, overflow: false);

        // level 0: everything at full size; level 1: magnifier; level 2: icon-only tools
        for (var level = 0; level <= 2; level++)
        {
            var collapsed = level >= 1 && !input.SearchForcedOpen;
            var right = RightWidth(input, collapsed, level >= 2, menu: false);
            var total = allTabs + input.GroupGap + right;
            if (total <= available)
                return new DatabaseToolbarState(level, collapsed, level >= 2, false, all, [], total);
        }

        // level 3: view tabs overflow into "More"; level 4: the tools also fold into "…"
        var searchCollapsed = !input.SearchForcedOpen;
        for (var level = 3; level <= 4; level++)
        {
            var right = RightWidth(input, searchCollapsed, true, menu: level == 4);
            var tabs = FitTabs(input, available - input.GroupGap - right);
            if (tabs is { } t)
                return new DatabaseToolbarState(level, searchCollapsed, true, level == 4, t.Visible, all.Except(t.Visible).ToList(), t.Width + input.GroupGap + right);
        }

        // level 5 (a narrow column): the tools take a second line under the tabs, so nothing is ever cut off.
        var iconsFit = RightWidth(input, searchCollapsed, true, menu: false) <= available;
        var secondLine = RightWidth(input, searchCollapsed, true, menu: !iconsFit);
        var firstLine = FitTabs(input, available) ?? (VisibleSet(input, Math.Min(1, input.TabWidths.Count)) is var one
            ? (one, TabsWidth(input, one, overflow: one.Count < input.TabWidths.Count)) : default);
        return new DatabaseToolbarState(5, searchCollapsed, true, !iconsFit, firstLine.Visible, all.Except(firstLine.Visible).ToList(),
            Math.Max(firstLine.Width, secondLine), Wrapped: true);
    }

    /// <summary>The most view tabs (in order, the selected one always among them) that fit in <paramref name="budget"/>.</summary>
    private static (List<int> Visible, double Width)? FitTabs(DatabaseToolbarInput input, double budget)
    {
        var n = input.TabWidths.Count;
        var all = Enumerable.Range(0, n).ToList();
        var allWidth = TabsWidth(input, all, overflow: false);
        if (allWidth <= budget) return (all, allWidth);
        for (var count = n - 1; count >= 1; count--)
        {
            var visible = VisibleSet(input, count);
            var width = TabsWidth(input, visible, overflow: true);
            if (width <= budget) return (visible, width);
        }
        return null;
    }

    /// <summary>The first <paramref name="count"/> views, with the selected one swapped in for the last slot when it would be hidden.</summary>
    public static List<int> VisibleSet(DatabaseToolbarInput input, int count)
    {
        var visible = Enumerable.Range(0, count).ToList();
        var selected = input.SelectedTab;
        if (selected >= count && selected < input.TabWidths.Count && count > 0)
            visible[^1] = selected;
        return visible;
    }

    private static double TabsWidth(DatabaseToolbarInput input, IReadOnlyList<int> visible, bool overflow)
    {
        var parts = visible.Select(i => input.TabWidths[i]).ToList();
        if (overflow) parts.Add(input.MoreWidth);
        if (input.AddViewWidth > 0) parts.Add(input.AddViewWidth);
        return Sum(parts, input.Spacing);
    }

    private static double RightWidth(DatabaseToolbarInput input, bool searchCollapsed, bool iconsOnly, bool menu)
    {
        var parts = new List<double> { searchCollapsed ? input.SearchCollapsedWidth : input.SearchExpandedWidth };
        if (menu) { if (input.ToolFullWidths.Count > 0) parts.Add(input.ActionsMenuWidth); }
        else parts.AddRange(input.ToolFullWidths.Select(w => iconsOnly ? input.ToolIconWidth : w));
        if (input.NewWidth > 0) parts.Add(input.NewWidth);
        return Sum(parts, input.Spacing);
    }

    private static double Sum(IReadOnlyList<double> parts, double spacing) => parts.Count == 0 ? 0 : parts.Sum() + spacing * (parts.Count - 1);
}
