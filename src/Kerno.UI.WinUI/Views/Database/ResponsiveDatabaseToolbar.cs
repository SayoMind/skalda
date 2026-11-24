using Kerno.Core.Localization;
using Kerno.UI.WinUI.Helpers;
using Kerno.ViewModels.Layout;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.System;

namespace Kerno.UI.WinUI.Views.Database;

/// <summary>One view tab of the header.</summary>
internal sealed record ViewSpec(string Name, string Glyph, bool Selected, Action Select, MenuFlyout? ContextMenu);

/// <summary>One secondary tool (filter, sort, group, properties): its flyout is built on demand.</summary>
internal sealed record ToolSpec(string Id, string Glyph, string Label, Func<FlyoutBase> Flyout, bool Active);

/// <summary>The search field: its text, whether the user opened it, and what to do with a new query.</summary>
internal sealed class SearchSpec(string text, Func<bool> isOpen, Action<bool> setOpen, Action<string> commit)
{
    public string Text { get; } = text;
    public bool IsOpen { get => isOpen(); set => setOpen(value); }
    public void Commit(string query) => commit(query);
}

/// <summary>
/// The database header: view tabs on the left, search, tools and "New" on the right, all exactly 32 DIPs high.
/// It never overlaps, clips or scrolls. As the width drops it follows <see cref="DatabaseToolbarLayout"/>: the search box
/// folds into a magnifier, the tools lose their labels, view tabs move into a "+N" menu after the last tab that fits
/// (the selected view always stays visible), and finally the tools fold into one "…" menu.
/// Every control gets an explicit width computed from its text, so the arithmetic and the real layout agree.
/// </summary>
internal sealed partial class ResponsiveDatabaseToolbar : Grid
{
    private const double Spacing = 4, GroupGap = 12, SearchWidth = 200, IconSize = 14;

    private readonly List<FrameworkElement> _tabs = [];
    private readonly List<double> _tabWidths = [];
    private readonly IReadOnlyList<ViewSpec> _views;
    private readonly StackPanel _left = new() { Orientation = Orientation.Horizontal, Spacing = Spacing, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _right = new() { Orientation = Orientation.Horizontal, Spacing = Spacing, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button? _add;
    private readonly Button _more;
    private readonly TextBlock _moreText;
    private readonly Button _searchButton;
    private readonly TextBox _searchBox;
    private readonly SearchSpec _search;
    private readonly List<(ToolSpec Spec, Button Button, TextBlock Label, double FullWidth)> _tools = [];
    private readonly Button _actions;
    private readonly Button? _new;
    private string _applied = "";

    /// <summary>The last state that was applied (for tests and the layout audit).</summary>
    public DatabaseToolbarState? State { get; private set; }

    /// <summary>Where the selected-view pill was last drawn, per database: the next toolbar slides it from there.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, System.Runtime.CompilerServices.StrongBox<double>> PillPositions = new();
    private readonly object? _motionKey;
    private FrameworkElement? _selectedPill;

    public ResponsiveDatabaseToolbar(IReadOnlyList<ViewSpec> views, Button? addView, SearchSpec search, IReadOnlyList<ToolSpec> tools, Button? newButton, object? motionKey = null)
    {
        _motionKey = motionKey;
        _views = views;
        _search = search;
        _add = addView;
        _new = newButton;
        AutomationProperties.SetAutomationId(this, "DatabaseToolbar");
        MinHeight = Toolbar.Height; // every control is 32 high; a wrapped toolbar has two such lines
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = GroupGap });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Children.Add(_left);
        SetColumn(_right, 2);
        Children.Add(_right);

        foreach (var v in views)
        {
            var (cell, width) = TabCell(v);
            _tabs.Add(cell);
            _tabWidths.Add(width);
        }
        if (_add is not null) { Toolbar.Subtle(_add); _add.Width = Toolbar.Height; _add.Padding = new Thickness(0); }

        _moreText = DbUi.Text("+0", 13, DbUi.Secondary, trim: false);
        _more = Toolbar.Subtle(new Button { Content = DbUi.Row(4, _moreText, DbUi.Glyph("", 10)) });
        AutomationProperties.SetAutomationId(_more, "ViewOverflowButton");
        _more.Flyout = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        ((MenuFlyout)_more.Flyout).Opening += (_, _) => FillOverflowMenu();

        _searchButton = Toolbar.Subtle(new Button { Content = SearchIcon(search.Text.Length > 0), Width = Toolbar.Height, Padding = new Thickness(0) });
        AutomationProperties.SetAutomationId(_searchButton, "DatabaseSearchButton");
        AutomationProperties.SetName(_searchButton, L.T("common.search"));
        ToolTipService.SetToolTip(_searchButton, L.T("common.search"));
        _searchButton.Click += (_, _) => OpenSearch();

        _searchBox = Toolbar.Field(new TextBox { Text = search.Text, PlaceholderText = L.T("common.search"), Width = SearchWidth, Name = "DbSearchBox" });
        AutomationProperties.SetAutomationId(_searchBox, "DatabaseSearch");
        AutomationProperties.SetName(_searchBox, L.T("common.search"));
        _searchBox.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter) { e.Handled = true; _search.Commit(_searchBox.Text); }
            else if (e.Key == VirtualKey.Escape && _searchBox.Text.Length == 0) { e.Handled = true; CloseSearch(); }
        };
        _searchBox.LostFocus += (_, _) =>
        {
            if (_searchBox.Text != _search.Text) _search.Commit(_searchBox.Text);
            if (_searchBox.Text.Length == 0) CloseSearch();
        };

        foreach (var t in tools)
        {
            var label = DbUi.Text(t.Label, 14, trim: false);
            var icon = new Grid { Width = 16, Height = 16 };
            icon.Children.Add(new FontIcon { Glyph = t.Glyph, FontSize = IconSize, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            if (t.Active) icon.Children.Add(Badge());
            var b = Toolbar.Subtle(new Button { Content = DbUi.Row(6, icon, label) });
            if (t.Active) b.Foreground = DbUi.Res("AccentTextFillColorPrimaryBrush");
            AutomationProperties.SetAutomationId(b, t.Id);
            AutomationProperties.SetName(b, t.Label);
            ToolTipService.SetToolTip(b, t.Label);
            AutomationProperties.SetItemStatus(b, t.Active ? "active" : "");
            var spec = t;
            b.Click += (_, _) => spec.Flyout().ShowAt(b);
            _tools.Add((t, b, label, Math.Ceiling(16 + 16 + 6 + Measure(t.Label, 14, false)) + 2));
        }

        var actionsIcon = new Grid { Width = 16, Height = 16 };
        actionsIcon.Children.Add(new FontIcon { Glyph = "", FontSize = IconSize, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        if (tools.Any(t => t.Active)) actionsIcon.Children.Add(Badge());
        _actions = Toolbar.Subtle(new Button { Content = actionsIcon, Width = Toolbar.Height, Padding = new Thickness(0) });
        AutomationProperties.SetAutomationId(_actions, "DatabaseActionsButton");
        AutomationProperties.SetName(_actions, L.T("db.viewActions"));
        ToolTipService.SetToolTip(_actions, L.T("db.viewActions"));
        var actionsMenu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        foreach (var t in tools)
        {
            var spec = t;
            var item = DbUi.Item(t.Active ? $"{t.Label} •" : t.Label, () => spec.Flyout().ShowAt(_actions), t.Glyph);
            AutomationProperties.SetAutomationId(item, t.Id + "Item");
            actionsMenu.Items.Add(item);
        }
        _actions.Flyout = actionsMenu;

        if (_new is not null)
        {
            Toolbar.Accent(_new);
            _new.Width = Math.Ceiling(24 + Measure(_new.Content as string ?? "", 14, false)) + 4;
        }

        Apply(double.PositiveInfinity);
        LayoutUpdated += SlidePillOnce;
    }

    /// <summary>
    /// Switching views rebuilds the header; the accent pill then glides from where it was under the previous view to the
    /// new one (Windows 11 taskbar style) instead of jumping.
    /// </summary>
    private void SlidePillOnce(object? sender, object e)
    {
        if (_selectedPill is null || _motionKey is null || _selectedPill.ActualWidth <= 0 || _selectedPill.XamlRoot is null) return;
        LayoutUpdated -= SlidePillOnce;
        var x = _selectedPill.TransformToVisual(this).TransformPoint(new Point(0, 0)).X;
        var box = PillPositions.GetValue(_motionKey, _ => new System.Runtime.CompilerServices.StrongBox<double>(double.NaN));
        if (!double.IsNaN(box.Value)) Motion.SlideFromX(_selectedPill, (float)(box.Value - x));
        box.Value = x;
    }

    private double _available = double.PositiveInfinity;

    /// <summary>
    /// The real constraint arrives here, not in ActualWidth: an element wider than its slot is arranged at its own
    /// (larger) width and clipped, so its ActualWidth would never report the shortage. The forms are chosen for the
    /// offered width before the children are measured, and the toolbar never asks for more than it was offered.
    /// </summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        if (!double.IsInfinity(availableSize.Width))
        {
            _available = availableSize.Width;
            Apply(availableSize.Width);
        }
        var desired = base.MeasureOverride(availableSize);
        return double.IsInfinity(availableSize.Width) ? desired : new Size(Math.Min(desired.Width, availableSize.Width), desired.Height);
    }

    private static Ellipse Badge() => new()
    {
        Width = 6, Height = 6, Fill = DbUi.Res("AccentFillColorDefaultBrush"),
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -2, -3, 0),
    };

    private static Grid SearchIcon(bool active)
    {
        var g = new Grid { Width = 16, Height = 16 };
        g.Children.Add(new FontIcon { Glyph = "", FontSize = IconSize, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        if (active) g.Children.Add(Badge());
        return g;
    }

    /// <summary>A view tab with the Windows 11 taskbar "pill" under its label (inside the 32 DIP box).</summary>
    private (FrameworkElement Cell, double Width) TabCell(ViewSpec v)
    {
        var width = Math.Ceiling(16 + 12 + 6 + Measure(v.Name, 14, v.Selected)) + 2;
        var b = Toolbar.Subtle(new Button
        {
            Content = DbUi.Row(6, DbUi.Glyph(v.Glyph), DbUi.Text(v.Name, 14, v.Selected ? null : DbUi.Secondary, v.Selected, trim: false)),
            Width = width, HorizontalContentAlignment = HorizontalAlignment.Center,
        });
        AutomationProperties.SetAutomationId(b, "ViewTab");
        AutomationProperties.SetName(b, v.Name);
        AutomationProperties.SetItemStatus(b, v.Selected ? "selected" : "");
        ToolTipService.SetToolTip(b, v.Name);
        b.Click += (_, _) => v.Select();
        if (v.ContextMenu is not null) b.ContextFlyout = v.ContextMenu;

        var pill = new Border
        {
            Height = 3, Width = v.Selected ? 18 : 0, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 1), IsHitTestVisible = false,
            Background = v.Selected ? DbUi.Res("AccentFillColorDefaultBrush") : DbUi.Res("ControlStrongStrokeColorDefaultBrush"),
        };
        if (v.Selected) _selectedPill = pill;
        if (!v.Selected)
        {
            b.PointerEntered += (_, _) => pill.Width = 8;
            b.PointerExited += (_, _) => pill.Width = 0;
        }
        var cell = new Grid { Width = width, Height = Toolbar.Height };
        cell.Children.Add(b);
        cell.Children.Add(pill);
        return (cell, width);
    }

    private static double Measure(string text, double size, bool bold)
    {
        var probe = new TextBlock { Text = text, FontSize = size };
        if (bold) probe.FontWeight = FontWeights.SemiBold;
        probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return probe.DesiredSize.Width;
    }

    private DatabaseToolbarInput Input() => new(
        _tabWidths, Math.Max(0, _views.ToList().FindIndex(v => v.Selected)), _add is null ? 0 : Toolbar.Height,
        MoreWidth(), SearchWidth, Toolbar.Height, _search.IsOpen || _search.Text.Length > 0,
        _tools.Select(t => t.FullWidth).ToList(), Toolbar.Height, Toolbar.Height, _new?.Width ?? 0, Spacing, GroupGap);

    private double MoreWidth() => Math.Ceiling(16 + Measure("+" + _views.Count, 13, false) + 4 + 10) + 2;

    /// <summary>Puts every control in the form the current width allows.</summary>
    private void Apply(double width)
    {
        if (double.IsNaN(width) || width <= 0) return;
        var state = DatabaseToolbarLayout.Compute(Input(), width);
        var key = $"{state.Level}|{state.SearchCollapsed}|{state.ToolsInMenu}|{string.Join(",", state.VisibleTabs)}";
        State = state;
        if (key == _applied) return;
        _applied = key;

        // Level 5: the tools move to their own line under the tabs (two 32 DIP lines, 4 DIPs apart).
        if (state.Wrapped)
        {
            if (RowDefinitions.Count == 0)
            {
                RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }
            RowSpacing = Spacing;
            SetRow(_right, 1);
            SetColumn(_right, 0);
            SetColumnSpan(_right, 3);
            _right.HorizontalAlignment = HorizontalAlignment.Left;
        }
        else
        {
            RowDefinitions.Clear();
            RowSpacing = 0;
            SetRow(_right, 0);
            SetColumn(_right, 2);
            SetColumnSpan(_right, 1);
            _right.HorizontalAlignment = HorizontalAlignment.Stretch;
        }

        _left.Children.Clear();
        foreach (var i in state.VisibleTabs) _left.Children.Add(_tabs[i]);
        if (state.HasOverflow)
        {
            _moreText.Text = "+" + state.OverflowTabs.Count;
            _more.Width = MoreWidth();
            var names = string.Join(", ", state.OverflowTabs.Select(i => _views[i].Name));
            AutomationProperties.SetName(_more, L.T("db.moreViews", state.OverflowTabs.Count));
            ToolTipService.SetToolTip(_more, names);
            _left.Children.Add(_more);
        }
        if (_add is not null) _left.Children.Add(_add);

        _right.Children.Clear();
        _right.Children.Add(state.SearchCollapsed ? _searchButton : _searchBox);
        if (state.ToolsInMenu) { if (_tools.Count > 0) _right.Children.Add(_actions); }
        else
            foreach (var (_, button, label, full) in _tools)
            {
                label.Visibility = state.ToolLabelsHidden ? Visibility.Collapsed : Visibility.Visible;
                button.Width = state.ToolLabelsHidden ? Toolbar.Height : full;
                button.Padding = state.ToolLabelsHidden ? new Thickness(0) : new Thickness(8, 0, 8, 0);
                button.HorizontalContentAlignment = HorizontalAlignment.Center;
                _right.Children.Add(button);
            }
        if (_new is not null) _right.Children.Add(_new);
    }

    private void FillOverflowMenu()
    {
        var menu = (MenuFlyout)_more.Flyout;
        menu.Items.Clear();
        foreach (var i in State?.OverflowTabs ?? [])
        {
            var v = _views[i];
            var item = DbUi.Item(v.Name, v.Select, v.Glyph);
            AutomationProperties.SetAutomationId(item, "ViewOverflowItem");
            menu.Items.Add(item);
        }
    }

    private void OpenSearch()
    {
        _search.IsOpen = true;
        _applied = "";
        Apply(_available);
        // The field grows out of the magnifier instead of popping in.
        var grow = new DoubleAnimation { From = Toolbar.Height, To = SearchWidth, Duration = Services.AnimationConfigService.Duration(160), EnableDependentAnimation = true, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        Storyboard.SetTarget(grow, _searchBox);
        Storyboard.SetTargetProperty(grow, "Width");
        var sb = new Storyboard();
        sb.Children.Add(grow);
        sb.Completed += (_, _) => _searchBox.Width = SearchWidth;
        sb.Begin();
        DispatcherQueue.TryEnqueue(() => _searchBox.Focus(FocusState.Programmatic));
    }

    private void CloseSearch()
    {
        if (!_search.IsOpen) return;
        _search.IsOpen = false;
        _applied = "";
        Apply(_available);
    }
}
