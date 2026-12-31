using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace Skalda.UI.WinUI;

/// <summary>
/// Browser-style tab strip scrolling and adaptive compact headers:
/// hides built-in arrow buttons and scrollbar track completely, scrolls horizontally via vertical/horizontal mouse wheel
/// or trackpad gesture, and aligns the viewport to whole spines at rest.
/// </summary>
public sealed partial class MainWindow
{
    private readonly List<(UIElement Element, long Token)> _hiddenScrollElements = [];

    private void HideScrollElement(FrameworkElement element)
    {
        HideTemplateScrollElement(element);
        var token = element.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => HideTemplateScrollElement(element));
        _hiddenScrollElements.Add((element, token));
    }

    private ScrollViewer? _tabScroller;
    private ScrollContentPresenter? _tabScrollContent;
    private System.Collections.Specialized.NotifyCollectionChangedEventHandler? _tabsCollectionChangedHandler;
    private ulong _lastTabWheelTimestamp;
    // Readable adaptive widths: up to 260 DIP on wide monitors so titles stay readable, collapsing smoothly to horizontal scroll at 10+ tabs
    private const double MinTabWidth = 112;
    private const double ComfortableMinTabWidth = 140;
    private const double MaxTabWidth = 260;
    private const double CompactTabTitleCutoff = 92;
    private bool _isTabStripCompact;

    /// <summary>Hooks the tab list's ScrollViewer for seamless wheel scrolling and compact width adaptation.</summary>
    private void SetUpTabScroll()
    {
        _tabList ??= Descendants(PageTabs).OfType<ListView>().FirstOrDefault(l => l.Name == "TabListView");
        if (_tabList is null) return;
        _tabList.ApplyTemplate();
        var scroller = Descendants(_tabList).OfType<ScrollViewer>().FirstOrDefault();
        if (scroller is null) return;
        scroller.ApplyTemplate();
        _tabScrollContent ??= Descendants(scroller).OfType<ScrollContentPresenter>().FirstOrDefault();
        if (_tabsCollectionChangedHandler is not null)
        {
            NeutralizeTabStripLeadingInsets();
            return;
        }
        _tabScroller = scroller;

        _tabScroller.HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
        NeutralizeTabStripLeadingInsets();
        _tabScroller.ViewChanged += TabViewportChanged;
        LeftFade.Width = RightFade.Width = Skalda.Core.Theming.ConceptATokens.TabFadeWidth;
        _tabScroller.LayoutUpdated += UpdateTabFades;

        foreach (var b in Descendants(_tabScroller).OfType<RepeatButton>()
            .Where(b => b.Name is "ScrollDecreaseButton" or "ScrollIncreaseButton")
            .ToList())
        {
            HideScrollElement(b);
        }
        foreach (var c in Descendants(_tabScroller).OfType<Border>()
            .Where(b => b.Name is "ScrollDecreaseButtonContainer" or "ScrollIncreaseButtonContainer")
            .ToList())
        {
            c.Width = 0;
            c.MaxWidth = 0;
            c.Padding = new Thickness(0);
            c.Margin = new Thickness(0);
            c.IsHitTestVisible = false;
            HideScrollElement(c);
        }

        // Consume wheel input before ScrollViewer can start a second, pixel-based
        // animation. Leave touch manipulation available and snap it at rest.
        UIElement wheelHost = _tabScrollContent ?? (UIElement)_tabList;
        var wheelHandler = new PointerEventHandler(TabStrip_PointerWheelChanged);
        wheelHost.AddHandler(UIElement.PointerWheelChangedEvent, wheelHandler, handledEventsToo: true);

        PageTabs.SizeChanged += (_, _) => UpdateTabAdaptiveBounds();
        TabStripActions.SizeChanged += (_, _) => UpdateTabAdaptiveBounds();
        TitleRightPlate.SizeChanged += (_, _) => UpdateTabAdaptiveBounds();
        _tabScroller.SizeChanged += (_, _) => { UpdateAllTabCompactHeaders(); QueueEnsureActiveTabInView(); };
        if (_tabScrollContent is not null)
            _tabScrollContent.SizeChanged += (_, _) => QueueEnsureActiveTabInView();
        if (Descendants(_tabScroller).OfType<ItemsPresenter>().FirstOrDefault() is { } presenter)
            presenter.SizeChanged += (_, _) => QueueEnsureActiveTabInView();
        _tabList.SizeChanged += (_, _) => { UpdateTabAdaptiveBounds(); QueueTabGeometry(); QueueEnsureActiveTabInView(); QueueTitleBarRegions(force: true); };
        _tabsCollectionChangedHandler = (_, _) => DispatcherQueue.TryEnqueue(() => { UpdateTabAdaptiveBounds(); QueueTitleBarRegions(force: true); });
        ViewModel.Tabs.CollectionChanged += _tabsCollectionChangedHandler;
        UpdateTabAdaptiveBounds();
    }

    private void TabViewportChanged(object? sender, ScrollViewerViewChangedEventArgs args)
    {
        if (!args.IsIntermediate && _slot > 0 && _tabScroller is { } view)
        {
            var aligned = SlotOffset(view, FirstSlot(view));
            if (Math.Abs(view.HorizontalOffset - aligned) > 0.5)
                view.ChangeView(aligned, null, null, disableAnimation: true);
        }
        UpdateTabFades(sender, args);
        SyncSheetCorners();
        PlaceTabCovers();
        QueueSheetShadow();
    }

    private void UpdateTabFades(object? sender, object args)
    {
        if (_windowClosed || _tabScroller is not { IsLoaded: true } view || !TabFades.IsLoaded) return;
        var first = FirstSlot(view);
        var left = _slot > 0 ? first > 0 : view.HorizontalOffset > 0.5;
        var right = _slot > 0 ? first < LastStart : view.ScrollableWidth - view.HorizontalOffset > 0.5;
        PreviousTabs.IsEnabled = left;
        NextTabs.IsEnabled = right;
        PreviousTabs.Opacity = left ? 1 : 0.32;
        NextTabs.Opacity = right ? 1 : 0.32;
        if (_slot > 0 && args is not ScrollViewerViewChangedEventArgs { IsIntermediate: true })
        {
            LeftFade.Visibility = RightFade.Visibility = Visibility.Collapsed;
            return;
        }
        // ScrollViewer includes trailing template space. Only shade real hidden content,
        // and never paint across the selected tab’s close glyph or leading icon.
        if ((left || right) && ViewModel.SelectedTab is { } tab &&
            PageTabs.ContainerFromItem(tab) is TabViewItem { IsLoaded: true } item)
        {
            var start = item.TransformToVisual(view).TransformPoint(default).X;
            var endOfTab = start + item.ActualWidth;
            if (start >= -0.5 && start < LeftFade.Width) left = false;
            if (endOfTab <= view.ActualWidth + 0.5 && endOfTab > view.ActualWidth - RightFade.Width) right = false;
        }
        LeftFade.Visibility = left ? Visibility.Visible : Visibility.Collapsed;
        RightFade.Visibility = right ? Visibility.Visible : Visibility.Collapsed;
        if (!left && !right) return;
        var x = view.TransformToVisual(TabFades).TransformPoint(default).X;
        var end = x + view.ActualWidth - RightFade.Width;
        if (Canvas.GetLeft(LeftFade) != x) Canvas.SetLeft(LeftFade, x);
        if (Canvas.GetLeft(RightFade) != end) Canvas.SetLeft(RightFade, end);
        var color = SolidBase(IsResolvedDark);
        if (LeftFade.Background is LinearGradientBrush brush && brush.GradientStops[0].Color == color) return;
        LinearGradientBrush Fade(bool reverse) => new()
        {
            StartPoint = new(reverse ? 1 : 0, 0), EndPoint = new(reverse ? 0 : 1, 0),
            GradientStops =
            {
                new GradientStop { Color = color },
                new GradientStop { Offset = 1, Color = Windows.UI.Color.FromArgb(0, color.R, color.G, color.B) }
            }
        };
        LeftFade.Background = Fade(false);
        RightFade.Background = Fade(true);
    }

    private void CleanupTabScrollSubscriptions()
    {
        foreach (var (element, token) in _hiddenScrollElements)
            element.UnregisterPropertyChangedCallback(UIElement.VisibilityProperty, token);
        _hiddenScrollElements.Clear();
        if (_tabScroller is not null)
        {
            _tabScroller.ViewChanged -= TabViewportChanged;
            _tabScroller.LayoutUpdated -= UpdateTabFades;
        }
        if (_tabsCollectionChangedHandler is not null)
        {
            ViewModel.Tabs.CollectionChanged -= _tabsCollectionChangedHandler;
            _tabsCollectionChangedHandler = null;
        }
    }

    private static void HideTemplateScrollElement(FrameworkElement e)
    {
        if (e.Visibility != Visibility.Collapsed) e.Visibility = Visibility.Collapsed;
    }

    private void TabStrip_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (_tabScroller is null || _tabScroller.ScrollableWidth <= 0.5) return;
        var pt = e.GetCurrentPoint(_tabScroller);
        if (pt.Timestamp != 0 && pt.Timestamp == _lastTabWheelTimestamp) return;
        _lastTabWheelTimestamp = pt.Timestamp;
        var props = pt.Properties;
        var delta = props.MouseWheelDelta;
        if (delta == 0) return;
        if (_slot > 0)
        {
            ShiftStrip(Math.Sign(props.IsHorizontalMouseWheel ? delta : -delta));
            e.Handled = true;
            return;
        }
        var step = (props.IsHorizontalMouseWheel ? delta : -delta) * 0.75;
        var target = Math.Clamp(_tabScroller.HorizontalOffset + step, 0, _tabScroller.ScrollableWidth);
        _tabScroller.ChangeView(target, null, null, disableAnimation: !Services.AnimationConfigService.IsEnabled);
        e.Handled = true;
    }

    private double _slot;
    private int _visibleSlots;
    private int LastStart => Math.Max(0, ViewModel.Tabs.Count - _visibleSlots);
    private int FirstSlot(ScrollViewer view) => _slot <= 0 ? 0 :
        Math.Clamp((int)Math.Round(view.HorizontalOffset / _slot), 0, LastStart);

    // ItemsStackPanel estimates off-screen extents. Anchor to a realized spine
    // so a few pixels of estimation error cannot expose the preceding tab.
    private double SlotOffset(ScrollViewer view, int index)
    {
        index = Math.Clamp(index, 0, LastStart);
        if (index == 0) return 0;
        var target = index * _slot;
        if (PageTabs.ContainerFromItem(ViewModel.Tabs[index]) is TabViewItem { IsLoaded: true } item &&
            Math.Abs(item.ActualWidth - _slot) < 1)
        {
            var x = item.TransformToVisual(_tabScrollContent ?? (UIElement)view).TransformPoint(default).X;
            if (Math.Abs(view.HorizontalOffset + x - target) < _slot / 2)
                target = view.HorizontalOffset + x;
        }
        return Math.Clamp(target, 0, view.ScrollableWidth);
    }
    private void PageStrip_Click(object sender, RoutedEventArgs args) => ShiftStrip(ReferenceEquals(sender, PreviousTabs) ? -1 : 1);

    private void ShiftStrip(int direction)
    {
        if (_tabScroller is not { } view || _slot <= 0) return;
        var target = SlotOffset(view, FirstSlot(view) + direction);
        view.ChangeView(Math.Clamp(target, 0, view.ScrollableWidth), null, null, disableAnimation: true);
    }

    internal void UpdateTabAdaptiveBounds()
    {
        var count = ViewModel.Tabs.Count;
        var stripWidth = PageTabs.ActualWidth;
        var targetMax = MaxTabWidth;
        if (stripWidth > 0)
        {
            var rightW = TitleRightPlate.ActualWidth > 0 ? TitleRightPlate.ActualWidth : 204;
            var budget = Math.Max(MinTabWidth, stripWidth - rightW - 84);
            var overflow = count * MinTabWidth > budget;
            var available = Math.Max(MinTabWidth, budget - (overflow ? 80 : 0));
            var slots = Math.Max(1, Math.Floor(available / MinTabWidth));
            _visibleSlots = (int)slots;
            _slot = overflow ? Math.Min(MaxTabWidth, Math.Floor(available / slots)) : 0;
            PreviousTabs.Visibility = NextTabs.Visibility = overflow ? Visibility.Visible : Visibility.Collapsed;
            if (overflow) available = slots * _slot;
            if (_tabList is not null && Math.Abs(_tabList.MaxWidth - available) > 0.5)
                _tabList.MaxWidth = available;
            if (count > 0)
                targetMax = overflow ? _slot : Math.Clamp(Math.Floor(available / count), MinTabWidth, MaxTabWidth);
        }
        _isTabStripCompact = targetMax < CompactTabTitleCutoff;
        var targetMin = _slot > 0 ? _slot : _isTabStripCompact ? MinTabWidth : Math.Min(targetMax, ComfortableMinTabWidth);

        foreach (var item in _tabItems.Keys)
        {
            if (Math.Abs(item.MinWidth - targetMin) > 0.5)
                item.MinWidth = targetMin;
            if (Math.Abs(item.MaxWidth - targetMax) > 0.5)
                item.MaxWidth = targetMax;
            UpdateCompactTabHeader(item);
        }
        QueueEnsureActiveTabInView();
    }

    private bool _ensureQueued;
    internal void QueueEnsureActiveTabInView()
    {
        if (_tabScroller is null || _windowClosed || _ensureQueued) return;
        _ensureQueued = true;
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += AlignBeforeFrame;
        void AlignBeforeFrame(object? sender, object args)
        {
            Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= AlignBeforeFrame;
            _ensureQueued = false;
            if (_windowClosed || _tabScroller is null || ViewModel.SelectedTab is not { } active
                || PageTabs.ContainerFromItem(active) is not TabViewItem item || item.ActualWidth <= 0 || _tabScroller.ViewportWidth <= 0)
                return;
            try
            {
                UIElement viewport = _tabScrollContent ?? (UIElement)_tabScroller;
                var viewportWidth = _tabScrollContent is { ActualWidth: > 0 } scp ? scp.ActualWidth : _tabScroller.ViewportWidth;
                var r = item.TransformToVisual(viewport).TransformBounds(new Windows.Foundation.Rect(0, 0, item.ActualWidth, item.ActualHeight));
                var offset = _tabScroller.HorizontalOffset;
                if (r.Right > viewportWidth - 0.5)
                    offset = Math.Min(_tabScroller.ScrollableWidth, offset + (r.Right - viewportWidth));
                else if (r.Left < 0.5)
                    offset = Math.Max(0, offset + r.Left);
                if (_slot > 0)
                {
                    var selected = ViewModel.Tabs.IndexOf(active);
                    var start = FirstSlot(_tabScroller);
                    if (selected >= 0)
                        start = Math.Clamp(start, selected - _visibleSlots + 1, selected);
                    offset = SlotOffset(_tabScroller, start);
                }
                if (Math.Abs(offset - _tabScroller.HorizontalOffset) > 0.5)
                {
                    _tabScroller.ChangeView(offset, null, null, disableAnimation: true);
                    _tabScroller.UpdateLayout();
                    UpdateSheetShadow();
                }
            }
            catch (ArgumentException) { }
        }
    }

    internal void UpdateAllTabCompactHeaders()
    {
        foreach (var item in _tabItems.Keys)
            UpdateCompactTabHeader(item);
    }

    internal void UpdateCompactTabHeader(TabViewItem item)
    {
        var target = _isTabStripCompact ? Visibility.Collapsed : Visibility.Visible;
        foreach (var tb in Descendants(item).OfType<TextBlock>())
        {
            if (tb.Name == "TabTitleText" && tb.Visibility != target)
                tb.Visibility = target;
        }
    }

    /// <summary>For UI tests: whether the tab strip has horizontal scrollable overflow.</summary>
    internal bool TabStripOverflows => _tabScroller is { ScrollableWidth: > 0.5 };
}
