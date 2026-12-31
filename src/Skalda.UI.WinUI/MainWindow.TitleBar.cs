using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace Skalda.UI.WinUI;

/// <summary>
/// The single title strip: the sidebar/search pill, the page tabs, +, a free drag area, and the right-hand pill holding
/// Undo / Redo and unified 36×36 PathIcon window caption buttons (Minimize / Maximize / Close) on one 60 DIP line.
/// <para>
/// The strip is the window caption; controls are marked <see cref="NonClientRegionKind.Passthrough"/> and the custom
/// window buttons are registered as <see cref="NonClientRegionKind.Minimize"/>, <see cref="NonClientRegionKind.Maximize"/>,
/// and <see cref="NonClientRegionKind.Close"/> via <see cref="InputNonClientPointerSource"/> so native window dragging,
/// double-click maximize, and Windows 11 Snap Layouts keep working seamlessly.
/// </para>
/// </summary>
public sealed partial class MainWindow
{
    public const double TitleBarHeight = Skalda.Core.Theming.CoverGeometry.TitleBarHeight;
    private RectInt32[] _passthrough = [];
    private RectInt32[] _captionRect = [];
    private RectInt32[] _minRect = [], _maxRect = [], _closeRect = [];
    private NonClientRegionKind? _captionHoverKind, _captionPressedKind;
    private bool _regionsQueued;

    /// <summary>Set when the window closes (switching people reopens a new window): queued layout work then does nothing.</summary>
    private bool _windowClosed;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetWindowLongW(nint hwnd, int index);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int SetWindowLongW(nint hwnd, int index, int style);

    private void SetUpTitleBar()
    {
        Closed += (_, _) => _windowClosed = true;
        ExtendsContentIntoTitleBar = true;
        // Collapse the system caption strip so our unified 36×36 DIP PathIcon buttons render in their place.
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Collapsed;
        // Bind AppTitleBar (IsHitTestVisible=False, ZIndex=0) as the title bar host while UpdateTitleBarRegions()
        // explicitly punches forced Passthrough rects for LeftActivityRail (full height), WorkspaceTreePane,
        // TabListView, AddTabButton, UndoButton, and RedoButton so BOTH rail clicks AND tab wheel scroll work cleanly.
        SetTitleBar(AppTitleBar);
        ConfigureCloseButtonPalette();
        UpdateMaximizeGlyph();
        UpdateCaptionTooltips();

        var ncp = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
        ncp.PointerEntered += (_, args) => { _captionHoverKind = args.RegionKind; UpdateCaptionButtonVisualStates(); };
        ncp.PointerMoved += (_, args) =>
        {
            if (_captionHoverKind == args.RegionKind) return;
            _captionHoverKind = args.RegionKind;
            UpdateCaptionButtonVisualStates();
        };
        ncp.PointerExited += (_, args) =>
        {
            if (_captionHoverKind == args.RegionKind) _captionHoverKind = null;
            if (_captionPressedKind == args.RegionKind) _captionPressedKind = null;
            UpdateCaptionButtonVisualStates();
        };
        ncp.PointerPressed += (_, args) =>
        {
            _captionHoverKind = args.RegionKind;
            _captionPressedKind = args.RegionKind;
            UpdateCaptionButtonVisualStates();
            if (args.RegionKind == NonClientRegionKind.Caption)
                DismissActiveEditorPickers();
        };
        ncp.PointerReleased += (_, _) =>
        {
            _captionPressedKind = null;
            UpdateCaptionButtonVisualStates();
        };
        Activated += (_, args) =>
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated)
            {
                _captionHoverKind = null;
                _captionPressedKind = null;
                UpdateCaptionButtonVisualStates();
            }
            else
            {
                QueueTitleBarRegions(force: true);
            }
        };

        TitleDragArea.SizeChanged += (_, _) => QueueTitleBarRegions(force: true);
        RootGrid.SizeChanged += (_, _) => QueueTitleBarRegions(force: true);
        PageTabs.LayoutUpdated += (_, _) => QueueTitleBarRegions();
        LeftActivityRail.SizeChanged += (_, _) => QueueTitleBarRegions(force: true);
        SidebarToggleButton.SizeChanged += (_, _) => QueueTitleBarRegions();
        SidebarSearchButton.SizeChanged += (_, _) => QueueTitleBarRegions();
        WorkspaceTreePane.SizeChanged += (_, _) => QueueTitleBarRegions();
        TitleRightPlate.SizeChanged += (_, _) => QueueTitleBarRegions(force: true);
        WindowMaximizeButton.SizeChanged += (_, _) => QueueTitleBarRegions();
        WindowCloseButton.SizeChanged += (_, _) => QueueTitleBarRegions();
        RootGrid.Loaded += (_, _) =>
        {
            // Keep WS_CAPTION so the compositor extends the client area to the top edge.
            // Suppress the second set of native caption buttons exposed through UI Automation.
            const int styleIndex = -16, systemMenu = 0x00080000;
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            var style = GetWindowLongW(hwnd, styleIndex);
            if ((style & systemMenu) != 0) SetWindowLongW(hwnd, styleIndex, style & ~systemMenu);

            if (RootGrid.XamlRoot is { } root)
            {
                root.Changed += (_, _) => QueueTitleBarRegions(force: true);
                Services.DialogService.StateFor(root).Changed += () => QueueTitleBarRegions(force: true);
            } // DPI or size of the island
            QueueTitleBarRegions(force: true);
        };
    }

    private void ConfigureCloseButtonPalette()
    {
        var dark = IsResolvedDark;
        var restFg = WindowMinimizeButton.Foreground ?? Helpers.ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
        foreach (var theme in new[] { "Light", "Dark" })
        {
            var dict = WindowCloseButton.Resources.ThemeDictionaries.TryGetValue(theme, out var existing) && existing is ResourceDictionary rd
                ? rd : (ResourceDictionary)(WindowCloseButton.Resources.ThemeDictionaries[theme] = new ResourceDictionary());
            dict["ButtonForeground"] = Helpers.ThemeResolver.CloneBrush(restFg);
            dict["ButtonBackgroundPointerOver"] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xC4, 0x2B, 0x1C));
            dict["ButtonBackgroundPressed"] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xB2, 0x24, 0x17));
            dict["ButtonForegroundPointerOver"] = new SolidColorBrush(Microsoft.UI.Colors.White);
            dict["ButtonForegroundPressed"] = new SolidColorBrush(Microsoft.UI.Colors.White);
        }
        WindowCloseButton.Resources["ButtonBackgroundPointerOver"] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xC4, 0x2B, 0x1C));
        WindowCloseButton.Resources["ButtonBackgroundPressed"] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xB2, 0x24, 0x17));
        WindowCloseButton.Resources["ButtonForegroundPointerOver"] = new SolidColorBrush(Microsoft.UI.Colors.White);
        WindowCloseButton.Resources["ButtonForegroundPressed"] = new SolidColorBrush(Microsoft.UI.Colors.White);
        WindowCloseButton.Resources["ButtonForeground"] = Helpers.ThemeResolver.CloneBrush(restFg);
        WindowCloseButton.Foreground = restFg;
    }

    private void UpdateCaptionButtonVisualStates()
    {
        foreach (var (kind, btn) in new[]
        {
            (NonClientRegionKind.Minimize, WindowMinimizeButton),
            (NonClientRegionKind.Maximize, WindowMaximizeButton),
            (NonClientRegionKind.Close, WindowCloseButton),
        })
        {
            var state = _captionPressedKind == kind ? "Pressed" : _captionHoverKind == kind ? "PointerOver" : "Normal";
            VisualStateManager.GoToState(btn, state, true);
        }
    }

    internal void UpdateMaximizeGlyph()
    {
        var maximized = AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized };
        WindowMaximizeIcon.Data = Helpers.Icons.Geometry(maximized ? "win-restore" : "win-maximize");
        var label = Skalda.Core.Localization.L.T(maximized ? "win.restore" : "win.maximize");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(WindowMaximizeButton, label);
        ToolTipService.SetToolTip(WindowMaximizeButton, label);
    }

    internal void UpdateCaptionTooltips()
    {
        var minLabel = Skalda.Core.Localization.L.T("win.minimize");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(WindowMinimizeButton, minLabel);
        ToolTipService.SetToolTip(WindowMinimizeButton, minLabel);
        var closeLabel = Skalda.Core.Localization.L.T("win.close");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(WindowCloseButton, closeLabel);
        ToolTipService.SetToolTip(WindowCloseButton, closeLabel);
        UpdateMaximizeGlyph();
    }

    private void WindowMinimize_Click(object sender, RoutedEventArgs e)
    {
        if (AppWindow.Presenter is OverlappedPresenter p) p.Minimize();
    }

    private void WindowMaximize_Click(object sender, RoutedEventArgs e)
    {
        if (AppWindow.Presenter is not OverlappedPresenter p) return;
        if (p.State == OverlappedPresenterState.Maximized) p.Restore(); else p.Maximize();
        UpdateMaximizeGlyph();
        DispatcherQueue.TryEnqueue(() => { if (!_windowClosed) UpdateMaximizeGlyph(); });
    }

    private void WindowClose_Click(object sender, RoutedEventArgs e) => Close();

    private bool _forceRegionsUpdate;

    /// <summary>Coalesces the many layout passes of a resize or a tab change into one region update.</summary>
    private void QueueTitleBarRegions(bool force = false)
    {
        if (force) _forceRegionsUpdate = true;
        if (_windowClosed) return;
        if (force && !_regionsQueued)
        {
            _regionsQueued = true;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, RunQueuedTitleBarRegions);
            return;
        }
        if (_regionsQueued) return;
        _regionsQueued = true;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, RunQueuedTitleBarRegions);
    }

    private void RunQueuedTitleBarRegions()
    {
        var forceNow = _forceRegionsUpdate;
        _forceRegionsUpdate = false;
        _regionsQueued = false;
        if (_windowClosed) return;
        try { UpdateTitleBarRegions(forceNow); }
        catch (Exception ex) { Skalda.Core.Diagnostics.Log.Warning("Title bar regions not updated", ex); }
    }

    private bool IsAnyOverlayOpen =>
        ViewModel.Settings.IsOpen ||
        (RootGrid.XamlRoot is { } root && Services.DialogService.StateFor(root).IsOpen);

    /// <summary>The interactive controls in the caption strip (other than custom min/max/close regions).</summary>
    private IEnumerable<FrameworkElement> TitleBarInteractiveElements()
    {
        if (IsAnyOverlayOpen)
        {
            // The scrim covers the caption strip as well as the content.
            yield return RootGrid;
            yield break;
        }
        yield return LeftActivityRail;
        if (ViewModel.IsSidebarOpen && WorkspaceTreePane.Visibility == Visibility.Visible)
            yield return WorkspaceTreePane;
        _tabList ??= Descendants(PageTabs).OfType<ListView>().FirstOrDefault(l => l.Name == "TabListView");
        if (_tabList is not null) yield return _tabList;
        yield return PreviousTabs;
        yield return NextTabs;
        yield return AddTabButton;
        yield return UndoButton;
        yield return RedoButton;
    }

    private ListView? _tabList;

    /// <summary>Physical-pixel rectangle of an element relative to the window's client area (null when it is not shown).</summary>
    internal RectInt32? PhysicalBounds(FrameworkElement e, bool clampToTitleStrip = true)
    {
        if (e.Visibility != Visibility.Visible || e.ActualWidth < 1 || e.ActualHeight < 1 || e.XamlRoot is null) return null;
        try
        {
            var r = e.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, e.ActualWidth, e.ActualHeight));
            var bottom = clampToTitleStrip ? Math.Min(r.Bottom, TitleBarHeight * ZoomFactor()) : r.Bottom;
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

    private void UpdateTitleBarRegions(bool force = false)
    {
        UpdateCaptionButtonsSpace();
        var passthroughList = new List<RectInt32>();
        foreach (var el in TitleBarInteractiveElements())
        {
            // Keep the full vertical rail height pass-through as defense-in-depth on Windows 10 & Windows 11
            var rect = PhysicalBounds(el, clampToTitleStrip: !ReferenceEquals(el, LeftActivityRail));
            if (rect is { } r) passthroughList.Add(r);
        }
        var passthrough = passthroughList.ToArray();
        var caption = !IsAnyOverlayOpen && PhysicalBounds(TitleDragArea) is { } rCap ? [rCap] : Array.Empty<RectInt32>();
        var min = PhysicalBounds(WindowMinimizeButton) is { } rMin && !IsAnyOverlayOpen ? [rMin] : Array.Empty<RectInt32>();
        var max = PhysicalBounds(WindowMaximizeButton) is { } rMax && !IsAnyOverlayOpen ? [rMax] : Array.Empty<RectInt32>();
        var close = PhysicalBounds(WindowCloseButton) is { } rClose && !IsAnyOverlayOpen ? [rClose] : Array.Empty<RectInt32>();
        if (!force && caption.SequenceEqual(_captionRect) && passthrough.SequenceEqual(_passthrough) && min.SequenceEqual(_minRect) && max.SequenceEqual(_maxRect) && close.SequenceEqual(_closeRect))
            return;
        _captionRect = caption;
        _passthrough = passthrough;
        _minRect = min;
        _maxRect = max;
        _closeRect = close;
        try
        {
            var ncp = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
            ncp.SetRegionRects(NonClientRegionKind.Passthrough, passthrough);
            ncp.SetRegionRects(NonClientRegionKind.Minimize, min);
            ncp.SetRegionRects(NonClientRegionKind.Maximize, max);
            ncp.SetRegionRects(NonClientRegionKind.Close, close);
        }
        catch (Exception ex) { Skalda.Core.Diagnostics.Log.Warning("Could not set the title bar pass-through regions", ex); }
    }

    /// <summary>Synchronizes the shared 36 DIP shell slot and measures the exact Close edge and Maximize center axis.</summary>
    private void UpdateCaptionButtonsSpace()
    {
        Helpers.ShellGrid.SetSlot(Helpers.Toolbar.ShellSize);
        if (RootGrid.ActualWidth <= 0) return;
        try
        {
            if (WindowCloseButton.ActualWidth > 0)
            {
                var closeRight = WindowCloseButton.TransformToVisual(RootGrid).TransformPoint(new Windows.Foundation.Point(WindowCloseButton.ActualWidth, 0)).X;
                Helpers.ShellGrid.SetTrailingEdgeOffset(Math.Max(0, RootGrid.ActualWidth - closeRight));
            }
            if (WindowMaximizeButton.ActualWidth > 0)
            {
                var maxCenter = WindowMaximizeButton.TransformToVisual(RootGrid).TransformPoint(new Windows.Foundation.Point(WindowMaximizeButton.ActualWidth / 2, 0)).X;
                Helpers.ShellGrid.SetMaximizeCenterFromTrailing(Math.Max(40, RootGrid.ActualWidth - maxCenter));
            }
        }
        catch (ArgumentException) { }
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
