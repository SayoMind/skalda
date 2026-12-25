using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace Skalda.UI.WinUI;

/// <summary>
/// Browser-style tab strip scrolling and adaptive compact headers:
/// hides built-in arrow buttons and scrollbar track completely, scrolls horizontally via vertical/horizontal mouse wheel
/// or trackpad gesture, and hides tab titles smoothly when narrowed down to the 68 DIP emoji + × minimum.
/// </summary>
public sealed partial class MainWindow
{
    private ScrollViewer? _tabScroller;
    private ScrollContentPresenter? _tabScrollContent;
    private System.Collections.Specialized.NotifyCollectionChangedEventHandler? _tabsCollectionChangedHandler;
    private ulong _lastTabWheelTimestamp;
    // Readable minimum tab width so 12+ open tabs keep recognizable title prefixes and engage horizontal scroll instead of collapsing into identical icons
    private const double MinTabWidth = 116;
    private const double ComfortableMinTabWidth = 128;
    private const double MaxTabWidth = 210;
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
        if (_tabScroller is not null)
        {
            NeutralizeTabStripLeadingInsets();
            return;
        }
        _tabScroller = scroller;

        _tabScroller.HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
        NeutralizeTabStripLeadingInsets();
        _tabScroller.ViewChanged += (_, _) => { SyncSheetCorners(); PlaceTabCovers(); QueueSheetShadow(); };

        foreach (var b in Descendants(_tabScroller).OfType<RepeatButton>()
            .Where(b => b.Name is "ScrollDecreaseButton" or "ScrollIncreaseButton")
            .ToList())
        {
            HideTemplateScrollElement(b);
            b.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => HideTemplateScrollElement(b));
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
            HideTemplateScrollElement(c);
            c.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => HideTemplateScrollElement(c));
        }

        // Hook wheel scrolling on _tabList only (bubbles from every TabViewItem and _tabScroller exactly once; attaching to both doubled every wheel step)
        var wheelHandler = new PointerEventHandler(TabStrip_PointerWheelChanged);
        _tabList.AddHandler(UIElement.PointerWheelChangedEvent, wheelHandler, handledEventsToo: true);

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

    private void CleanupTabScrollSubscriptions()
    {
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
        var step = (props.IsHorizontalMouseWheel ? delta : -delta) * 0.75;
        var target = Math.Clamp(_tabScroller.HorizontalOffset + step, 0, _tabScroller.ScrollableWidth);
        _tabScroller.ChangeView(target, null, null, disableAnimation: !Services.AnimationConfigService.IsEnabled);
        e.Handled = true;
    }

    internal void UpdateTabAdaptiveBounds()
    {
        var count = ViewModel.Tabs.Count;
        var stripWidth = PageTabs.ActualWidth;
        var targetMax = MaxTabWidth;
        if (stripWidth > 0)
        {
            var rightW = TitleRightPlate.ActualWidth > 0 ? TitleRightPlate.ActualWidth : 204;
            var actionsW = TabStripActions.ActualWidth > 0 ? TabStripActions.ActualWidth : 36;
            var reserved = Math.Max(272, actionsW + rightW + 40);
            var available = Math.Max(MinTabWidth, stripWidth - reserved);
            if (_tabList is not null && Math.Abs(_tabList.MaxWidth - available) > 0.5)
                _tabList.MaxWidth = available;
            if (count > 0)
                targetMax = Math.Clamp(Math.Floor(available / count), MinTabWidth, MaxTabWidth);
        }
        _isTabStripCompact = targetMax < CompactTabTitleCutoff;
        var targetMin = _isTabStripCompact ? MinTabWidth : Math.Min(targetMax, ComfortableMinTabWidth);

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

    internal void QueueEnsureActiveTabInView()
    {
        if (_tabScroller is null || _windowClosed) return;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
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
                    offset = Math.Min(_tabScroller.ScrollableWidth, offset + (r.Right - viewportWidth) + 2);
                else if (r.Left < 0.5)
                    offset = Math.Max(0, offset + r.Left - 2);
                if (Math.Abs(offset - _tabScroller.HorizontalOffset) > 0.5)
                    _tabScroller.ChangeView(offset, null, null, disableAnimation: !Services.AnimationConfigService.IsEnabled);
            }
            catch (ArgumentException) { }
        });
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
