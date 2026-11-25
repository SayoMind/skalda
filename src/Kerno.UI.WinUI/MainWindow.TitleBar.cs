using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace Kerno.UI.WinUI;

/// <summary>
/// The single title strip (as in Edge or the Windows 11 File Explorer): the sidebar button, the page tabs, +, a free drag area,
/// Undo / Redo and the system caption buttons on one 48 DIP line.
/// <para>
/// The whole strip is the window caption (drag, double-click to maximize, Snap Layouts on the maximize button stay native).
/// Every control on it is cut out as a <see cref="NonClientRegionKind.Passthrough"/> region through
/// <see cref="InputNonClientPointerSource"/>. The rectangles are physical pixels: DIP bounds from
/// <see cref="UIElement.TransformToVisual"/> (which already includes the 8K/16K zoom of the root) times
/// <see cref="XamlRoot.RasterizationScale"/>, so they stay exact at 100–400 % DPI and when the window moves between monitors.
/// </para>
/// </summary>
public sealed partial class MainWindow
{
    public const double TitleBarHeight = 48;
    private RectInt32[] _passthrough = [];
    private bool _regionsQueued;

    /// <summary>Set when the window closes (switching people reopens a new window): queued layout work then does nothing.</summary>
    private bool _windowClosed;

    private void SetUpTitleBar()
    {
        Closed += (_, _) => _windowClosed = true;
        ExtendsContentIntoTitleBar = true;
        // "Tall" caption buttons are 48 DIP high: the same height as the strip, so the tabs, Undo / Redo and the caption
        // buttons share one line and one vertical centre.
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        SetTitleBar(AppTitleBar);
        AppTitleBar.SizeChanged += (_, _) => QueueTitleBarRegions();
        PageTabs.LayoutUpdated += (_, _) => QueueTitleBarRegions();
        SidebarToggleButton.SizeChanged += (_, _) => QueueTitleBarRegions();
        RootGrid.Loaded += (_, _) =>
        {
            if (RootGrid.XamlRoot is { } root) root.Changed += (_, _) => QueueTitleBarRegions(); // DPI or size of the island
            QueueTitleBarRegions();
        };
    }

    /// <summary>Coalesces the many layout passes of a resize or a tab change into one region update.</summary>
    private void QueueTitleBarRegions()
    {
        if (_regionsQueued || _windowClosed) return;
        _regionsQueued = true;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _regionsQueued = false;
            if (_windowClosed) return;
            try { UpdateTitleBarRegions(); }
            catch (Exception ex) { Kerno.Core.Diagnostics.Log.Warning("Title bar regions not updated", ex); }
        });
    }

    /// <summary>The elements of the strip that take clicks.</summary>
    private IEnumerable<FrameworkElement> TitleBarInteractiveElements()
    {
        yield return SidebarToggleButton;
        _tabList ??= Descendants(PageTabs).OfType<ListView>().FirstOrDefault(l => l.Name == "TabListView");
        if (_tabList is not null) yield return _tabList;
        // the ◂ ▸ pair (only while the tabs overflow; a collapsed pair has no bounds) and +
        if (_tabScrollShown)
        {
            yield return TabScrollLeftButton;
            yield return TabScrollRightButton;
        }
        yield return AddTabButton;
        yield return UndoButton;
        yield return RedoButton;
    }

    private ListView? _tabList;

    /// <summary>Physical-pixel rectangle of an element relative to the window's client area (null when it is not shown).</summary>
    internal RectInt32? PhysicalBounds(FrameworkElement e)
    {
        if (e.Visibility != Visibility.Visible || e.ActualWidth < 1 || e.ActualHeight < 1 || e.XamlRoot is null) return null;
        try
        {
            var r = e.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, e.ActualWidth, e.ActualHeight));
            // only the part inside the strip matters (the tab list is as tall as the strip; nothing below it is caption)
            var bottom = Math.Min(r.Bottom, TitleBarHeight * ZoomFactor());
            if (bottom <= r.Top) return null;
            var scale = e.XamlRoot.RasterizationScale;
            var x = (int)Math.Floor(r.X * scale);
            var y = (int)Math.Floor(r.Y * scale);
            var w = (int)Math.Ceiling(r.Right * scale) - x;
            var h = (int)Math.Ceiling(bottom * scale) - y;
            return new RectInt32(x, y, w, h);
        }
        catch (ArgumentException) { return null; } // not in the visual tree (yet)
    }

    private double ZoomFactor() => RootGrid.RenderTransform is ScaleTransform s ? s.ScaleY : 1.0;

    private void UpdateTitleBarRegions()
    {
        UpdateCaptionButtonsSpace();
        var rects = TitleBarInteractiveElements().Select(PhysicalBounds).OfType<RectInt32>().ToArray();
        if (rects.SequenceEqual(_passthrough)) return;
        _passthrough = rects;
        try
        {
            InputNonClientPointerSource.GetForWindowId(AppWindow.Id).SetRegionRects(NonClientRegionKind.Passthrough, rects);
        }
        catch (Exception ex) { Kerno.Core.Diagnostics.Log.Warning("Could not set the title bar pass-through regions", ex); }
    }

    /// <summary>Room for the system caption buttons at the end of the tab strip (their width comes from the system, in physical pixels).</summary>
    private void UpdateCaptionButtonsSpace()
    {
        var scale = RootGrid.XamlRoot?.RasterizationScale ?? 1.0;
        var inset = AppWindow.TitleBar.RightInset / scale / ZoomFactor();
        // the work area already keeps 8 DIP from the window edge
        var width = Math.Max(0, inset - 8);
        if (Math.Abs(CaptionButtonsColumn.Width.Value - width) > 0.5) CaptionButtonsColumn.Width = new GridLength(width);
        // one grid column = one caption button (Minimize / Maximize / Close); Undo and Redo take the two columns before them
        if (inset > 1)
        {
            var slot = inset / 3;
            Helpers.ShellGrid.SetSlot(slot);
            foreach (var column in new[] { UndoSlotColumn, RedoSlotColumn })
                if (Math.Abs(column.Width.Value - Helpers.ShellGrid.Slot) > 0.25) column.Width = new GridLength(Helpers.ShellGrid.Slot);
        }
    }

    /// <summary>For the UI tests: the centres (window DIPs) of Undo and Redo and the grid column width.</summary>
    internal (double Undo, double Redo, double Slot)? RightGrid()
    {
        try
        {
            double C(FrameworkElement e) => e.TransformToVisual(RootGrid).TransformPoint(new Windows.Foundation.Point(e.ActualWidth / 2, 0)).X;
            return (C(UndoButton), C(RedoButton), Helpers.ShellGrid.Slot);
        }
        catch (ArgumentException) { return null; }
    }

    /// <summary>The pass-through rectangles last sent to the system (for the hit-test accuracy tests through the layout audit).</summary>
    internal IReadOnlyList<RectInt32> TitleBarPassthrough => _passthrough;
}
