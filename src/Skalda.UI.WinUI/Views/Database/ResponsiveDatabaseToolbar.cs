using Skalda.Core.Localization;
using Skalda.UI.WinUI.Helpers;
using Skalda.ViewModels.Layout;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.System;

namespace Skalda.UI.WinUI.Views.Database;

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
/// The database header: view tabs on the left (inside a wheel-scrollable container with natural Auto sizing and zero text truncation),
/// search, tools and "New" on the right, all exactly 32 DIPs high.
/// Control widths are measured directly from the live realized controls in <see cref="MeasureOverride"/> (accounting for the real
/// 16 DIP PathIcon layout box, active page FontFamily, SemiBold weight, and XamlRoot DPI scale) so view labels never clip.
/// </summary>
internal sealed partial class ResponsiveDatabaseToolbar : Grid
{
    private const double Spacing = 4, GroupGap = 12, SearchWidth = 200, IconSize = 16;
    private const double NaturalWidthSafetyBuffer = 4;

    private readonly List<FrameworkElement> _tabs = [];
    private readonly List<Button> _tabButtons = [];
    private readonly List<double> _tabWidths = [];
    private readonly IReadOnlyList<ViewSpec> _views;
    private readonly StackPanel _left = new() { Orientation = Orientation.Horizontal, Spacing = Spacing, VerticalAlignment = VerticalAlignment.Center };
    private readonly ScrollViewer _leftScroller;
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
    private double _lastMeasuredScale = -1;

    /// <summary>The last state that was applied (for tests and the layout audit).</summary>
    public DatabaseToolbarState? State { get; private set; }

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
        MinHeight = Toolbar.Height;
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = GroupGap });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _leftScroller = new ScrollViewer
        {
            Content = _left,
            HorizontalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollMode = ScrollMode.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(0),
            BorderThickness = new Thickness(0),
        };
        _leftScroller.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(LeftScroller_PointerWheelChanged), handledEventsToo: true);

        var strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Spacing };
        strip.Children.Add(_leftScroller);
        Children.Add(strip);
        Loaded += (_, _) => InvalidateWidths();
        RegisterPropertyChangedCallback(LanguageProperty, (_, _) => InvalidateWidths());
        void InvalidateWidths()
        {
            _lastMeasuredScale = -1;
            _applied = "";
            InvalidateMeasure();
        }
        SetColumn(_right, 2);
        Children.Add(_right);

        foreach (var v in views)
        {
            var (cell, btn, width) = TabCell(v);
            _tabs.Add(cell);
            _tabButtons.Add(btn);
            _tabWidths.Add(width);
        }
        if (_add is not null) { Toolbar.Subtle(_add); _add.Width = Toolbar.Height; _add.Padding = new Thickness(0); }

        _moreText = DbUi.Text("+0", 13, DbUi.Secondary, trim: false);
        _more = Toolbar.Subtle(new Button
        {
            Content = DbUi.Row(4, _moreText, DbUi.Glyph("", 10)),
            Padding = new Thickness(10, 0, 10, 0),
        });
        strip.Children.Add(_more);
        if (_add != null) strip.Children.Add(_add);
        foreach (var button in _tabButtons)
            button.RegisterPropertyChangedCallback(Control.FontSizeProperty, (_, _) => InvalidateWidths());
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
            icon.Children.Add(Skalda.UI.WinUI.Helpers.Icons.FromGlyph(t.Glyph, IconSize));
            if (t.Active) icon.Children.Add(Badge());
            var b = Toolbar.Subtle(new Button
            {
                Content = DbUi.Row(6, icon, label),
                Padding = new Thickness(10, 0, 10, 0),
            });
            if (t.Active) b.Foreground = DbUi.Res("AccentTextFillColorPrimaryBrush");
            AutomationProperties.SetAutomationId(b, t.Id);
            AutomationProperties.SetName(b, t.Label);
            ToolTipService.SetToolTip(b, t.Label);
            AutomationProperties.SetItemStatus(b, t.Active ? "active" : "");
            var spec = t;
            b.Click += (_, _) =>
            {
                var f = spec.Flyout();
                ThemeResolver.SyncFlyoutTheme(f, b);
                f.ShowAt(b, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight });
            };
            _tools.Add((t, b, label, MeasureNaturalWidth(b)));
        }

        var actionsIcon = new Grid { Width = 16, Height = 16 };
        actionsIcon.Children.Add(Skalda.UI.WinUI.Helpers.Icons.FromGlyph("", IconSize));
        if (tools.Any(t => t.Active)) actionsIcon.Children.Add(Badge());
        _actions = Toolbar.Subtle(new Button { Content = actionsIcon, Width = Toolbar.Height, Padding = new Thickness(0) });
        AutomationProperties.SetAutomationId(_actions, "DatabaseActionsButton");
        AutomationProperties.SetName(_actions, L.T("db.viewActions"));
        ToolTipService.SetToolTip(_actions, L.T("db.viewActions"));
        var actionsMenu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        actionsMenu.Opening += (_, _) => ThemeResolver.SyncFlyoutTheme(actionsMenu, _actions);
        foreach (var t in tools)
        {
            var spec = t;
            var item = DbUi.Item(t.Active ? $"{t.Label} •" : t.Label, () =>
            {
                var f = spec.Flyout();
                ThemeResolver.SyncFlyoutTheme(f, _actions);
                f.ShowAt(_actions, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight });
            }, t.Glyph);
            AutomationProperties.SetAutomationId(item, t.Id + "Item");
            actionsMenu.Items.Add(item);
        }
        _actions.Flyout = actionsMenu;

        if (_new is not null)
        {
            Toolbar.Accent(_new);
            _new.Padding = new Thickness(12, 0, 12, 0);
            _new.Width = double.NaN;
        }

        Apply(double.PositiveInfinity);
        LayoutUpdated += SlidePillOnce;
    }

    private void LeftScroller_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (_leftScroller.ScrollableWidth <= 0.5) return;
        var props = e.GetCurrentPoint(_leftScroller).Properties;
        var delta = props.MouseWheelDelta;
        if (delta == 0) return;
        var step = (props.IsHorizontalMouseWheel ? delta : -delta) * 0.65;
        var target = Math.Clamp(_leftScroller.HorizontalOffset + step, 0, _leftScroller.ScrollableWidth);
        _leftScroller.ChangeView(target, null, null, disableAnimation: !Services.AnimationConfigService.IsEnabled);
        e.Handled = true;
    }

    private void SlidePillOnce(object? sender, object e)
    {
        if (_selectedPill is null || _motionKey is null || _selectedPill.ActualWidth <= 0 || _selectedPill.XamlRoot is null) return;
        LayoutUpdated -= SlidePillOnce;
        var x = _selectedPill.TransformToVisual(this).TransformPoint(new Point(0, 0)).X;
        var box = PillPositions.GetValue(_motionKey, _ => new System.Runtime.CompilerServices.StrongBox<double>(double.NaN));
        if (!double.IsNaN(box.Value)) Motion.SlideFastX(_selectedPill, (float)(box.Value - x), 110);
        box.Value = x;
    }

    private double _available = double.PositiveInfinity;

    private double MeasureNaturalWidth(FrameworkElement element)
    {
        var savedWidth = element.ReadLocalValue(WidthProperty);
        element.ClearValue(WidthProperty);
        element.Measure(new Size(double.PositiveInfinity, Toolbar.Height));
        var desired = Math.Max(Toolbar.Height, Math.Ceiling(element.DesiredSize.Width) + NaturalWidthSafetyBuffer);
        if (savedWidth is double d && !double.IsNaN(d))
            element.Width = d;
        return desired;
    }

    private void RefreshNaturalMeasurements()
    {
        var scale = XamlRoot?.RasterizationScale ?? 1.0;
        if (Math.Abs(scale - _lastMeasuredScale) < 0.001) return;
        _lastMeasuredScale = scale;
        for (var i = 0; i < _tabButtons.Count; i++)
            _tabWidths[i] = MeasureNaturalWidth(_tabButtons[i]);
        for (var i = 0; i < _tools.Count; i++)
        {
            var entry = _tools[i];
            var wasCollapsed = entry.Label.Visibility == Visibility.Collapsed;
            if (wasCollapsed) entry.Label.Visibility = Visibility.Visible;
            var fullW = MeasureNaturalWidth(entry.Button);
            if (wasCollapsed) entry.Label.Visibility = Visibility.Collapsed;
            _tools[i] = (entry.Spec, entry.Button, entry.Label, fullW);
        }
        _applied = "";
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        RefreshNaturalMeasurements();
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
        g.Children.Add(Skalda.UI.WinUI.Helpers.Icons.FromGlyph("", IconSize));
        if (active) g.Children.Add(Badge());
        return g;
    }

    /// <summary>A view tab with natural Auto text sizing (never clipping labels) and the accent indicator pill underneath.</summary>
    private (FrameworkElement Cell, Button Button, double Width) TabCell(ViewSpec v)
    {
        var label = DbUi.Text(v.Name, 14, v.Selected ? null : DbUi.Secondary, v.Selected, trim: false);
        label.TextTrimming = TextTrimming.None;
        label.TextWrapping = TextWrapping.NoWrap;

        var b = Toolbar.Subtle(new Button
        {
            Content = DbUi.Row(6, DbUi.Glyph(v.Glyph, IconSize), label),
            Padding = new Thickness(10, 0, 10, 0),
            MinWidth = 36,
            Width = double.NaN,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        });
        AutomationProperties.SetAutomationId(b, "ViewTab");
        AutomationProperties.SetName(b, v.Name);
        AutomationProperties.SetItemStatus(b, v.Selected ? "selected" : "");
        ToolTipService.SetToolTip(b, v.Name);
        b.Click += (_, _) => v.Select();
        if (v.ContextMenu is not null) b.ContextFlyout = v.ContextMenu;

        var pill = new Border
        {
            Height = 2.5,
            HorizontalAlignment = v.Selected ? HorizontalAlignment.Stretch : HorizontalAlignment.Center,
            Width = v.Selected ? double.NaN : 0,
            CornerRadius = new CornerRadius(1.5),
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = v.Selected ? new Thickness(10, 0, 10, 1) : new Thickness(0, 0, 0, 1),
            IsHitTestVisible = false,
            Background = v.Selected ? DbUi.Res("AccentFillColorDefaultBrush") : DbUi.Res("ControlStrongStrokeColorDefaultBrush"),
        };
        if (v.Selected) _selectedPill = pill;
        if (!v.Selected)
        {
            b.PointerEntered += (_, _) => pill.Width = 14;
            b.PointerExited += (_, _) => pill.Width = 0;
        }
        var naturalWidth = MeasureNaturalWidth(b);
        b.HorizontalAlignment = HorizontalAlignment.Stretch;
        var cell = new Grid { MinWidth = 36, Height = Toolbar.Height };
        cell.Children.Add(b);
        cell.Children.Add(pill);
        return (cell, b, naturalWidth);
    }

    private double MoreWidth()
    {
        var prev = _moreText.Text;
        _moreText.Text = "+" + Math.Max(1, _views.Count);
        var w = MeasureNaturalWidth(_more);
        _moreText.Text = prev;
        return w;
    }

    private double NewButtonWidth() => _new is null ? 0 : MeasureNaturalWidth(_new);

    private DatabaseToolbarInput Input() => new(
        _tabWidths, Math.Max(0, _views.ToList().FindIndex(v => v.Selected)), _add is null ? 0 : Toolbar.Height,
        MoreWidth(), SearchWidth, Toolbar.Height, _search.IsOpen || _search.Text.Length > 0,
        _tools.Select(t => t.FullWidth).ToList(), Toolbar.Height, Toolbar.Height, NewButtonWidth(), Spacing, GroupGap);

    /// <summary>Puts every control in the form the current width allows while capping left scroll viewport cleanly.</summary>
    private void Apply(double width)
    {
        if (double.IsNaN(width) || width <= 0) return;
        var input = Input();
        var state = DatabaseToolbarLayout.Compute(input, width);
        var key = $"{state.Level}|{state.SearchCollapsed}|{state.ToolsInMenu}|{string.Join(",", state.VisibleTabs)}|{Math.Round(width)}";
        State = state;
        if (key == _applied) return;
        _applied = key;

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
            _leftScroller.MaxWidth = double.IsInfinity(width) ? double.PositiveInfinity : Math.Max(Toolbar.Height, width);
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
            _more.Width = double.NaN;
            var names = string.Join(", ", state.OverflowTabs.Select(i => _views[i].Name));
            AutomationProperties.SetName(_more, L.T("db.moreViews", state.OverflowTabs.Count));
            ToolTipService.SetToolTip(_more, names);
        }
        _more.Visibility = state.HasOverflow ? Visibility.Visible : Visibility.Collapsed;

        _right.Children.Clear();
        _right.Children.Add(state.SearchCollapsed ? _searchButton : _searchBox);
        if (state.ToolsInMenu) { if (_tools.Count > 0) _right.Children.Add(_actions); }
        else
            foreach (var (_, button, label, _) in _tools)
            {
                label.Visibility = state.ToolLabelsHidden ? Visibility.Collapsed : Visibility.Visible;
                button.Width = state.ToolLabelsHidden ? Toolbar.Height : double.NaN;
                button.Padding = state.ToolLabelsHidden ? new Thickness(0) : new Thickness(10, 0, 10, 0);
                button.HorizontalContentAlignment = HorizontalAlignment.Center;
                _right.Children.Add(button);
            }
        if (_new is not null) _right.Children.Add(_new);

        var pinned = (_add == null ? 0 : Toolbar.Height + Spacing) + (state.HasOverflow ? MoreWidth() + Spacing : 0);
        _right.Measure(new Size(double.PositiveInfinity, Toolbar.Height));
        var reserve = state.Wrapped ? 0 : _right.DesiredSize.Width + GroupGap;
        _leftScroller.MaxWidth = Math.Max(0, width - pinned - reserve);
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
        if (!Services.AnimationConfigService.IsEnabled)
        {
            _searchBox.Width = SearchWidth;
            DispatcherQueue.TryEnqueue(() => _searchBox.Focus(FocusState.Programmatic));
            return;
        }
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
