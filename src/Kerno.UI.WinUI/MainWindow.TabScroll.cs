using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Kerno.UI.WinUI;

/// <summary>
/// Scrolling the tab strip. WinUI puts one scroll button at each end of the tab list; the left one sat over the sidebar button and kept
/// the first tab off the sheet's left edge. Kerno hides both and shows one compact pair, ◂ ▸, right after the last tab (before +), only
/// while the tabs are wider than the strip; the pair fades in and out.
/// </summary>
public sealed partial class MainWindow
{
    private ScrollViewer? _tabScroller;
    private bool _tabScrollShown;

    /// <summary>Finds the tab list's scroll viewer, hides the template's own scroll buttons and follows the strip's extent.</summary>
    private void SetUpTabScroll()
    {
        if (_tabScroller is not null) return;
        _tabList ??= Descendants(PageTabs).OfType<ListView>().FirstOrDefault(l => l.Name == "TabListView");
        if (_tabList is null) return;
        _tabScroller = Descendants(_tabList).OfType<ScrollViewer>().FirstOrDefault();
        if (_tabScroller is null) return;
        foreach (var b in Descendants(_tabScroller).OfType<RepeatButton>().Where(b => b.Name is "ScrollDecreaseButton" or "ScrollIncreaseButton").ToList())
        {
            HideTemplateScrollButton(b);
            b.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => HideTemplateScrollButton(b));
        }
        _tabScroller.ViewChanged += (_, _) => UpdateTabScrollButtons();
        _tabScroller.SizeChanged += (_, _) => UpdateTabScrollButtons();
        _tabScroller.LayoutUpdated += (_, _) => UpdateTabScrollButtons();
        UpdateTabScrollButtons();
    }

    private static void HideTemplateScrollButton(RepeatButton b)
    {
        if (b.Visibility != Visibility.Collapsed) b.Visibility = Visibility.Collapsed;
    }

    /// <summary>The pair shows while the tabs overflow; each arrow is enabled while there is something to scroll to on its side.</summary>
    private void UpdateTabScrollButtons()
    {
        if (_tabScroller is null) return;
        var overflow = _tabScroller.ScrollableWidth > 0.5;
        TabScrollLeftButton.IsEnabled = _tabScroller.HorizontalOffset > 0.5;
        TabScrollRightButton.IsEnabled = _tabScroller.HorizontalOffset < _tabScroller.ScrollableWidth - 0.5;
        if (overflow == _tabScrollShown) return;
        _tabScrollShown = overflow;
        if (overflow)
        {
            TabScrollButtons.Opacity = 0;
            TabScrollButtons.Visibility = Visibility.Visible;
            Helpers.Motion.FadeTo(TabScrollButtons, true, Kerno.Core.Theming.MotionTokens.RevealTransition.EnterMs);
        }
        else TabScrollButtons.Visibility = Visibility.Collapsed; // collapsed at once: + moves back next to the last tab
        QueueTitleBarRegions(); // the pair takes clicks inside the caption strip
    }

    /// <summary>One click scrolls by about one tab (160 DIP), smoothly.</summary>
    private void ScrollTabs(int direction)
    {
        if (_tabScroller is null) return;
        var target = Math.Clamp(_tabScroller.HorizontalOffset + direction * 160, 0, _tabScroller.ScrollableWidth);
        _tabScroller.ChangeView(target, null, null, disableAnimation: !Services.AnimationConfigService.IsEnabled);
    }

    private void TabScrollLeft_Click(object sender, RoutedEventArgs e) => ScrollTabs(-1);
    private void TabScrollRight_Click(object sender, RoutedEventArgs e) => ScrollTabs(1);

    /// <summary>For the UI tests: whether the tab strip overflows (and the ◂ ▸ pair is shown).</summary>
    internal bool TabStripOverflows => _tabScrollShown;
}
