using System.ComponentModel;
using System.Numerics;
using Kerno.Core.Theming;
using Kerno.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Path = Microsoft.UI.Xaml.Shapes.Path;
using Kerno.UI.WinUI.Helpers;
using Windows.UI;

namespace Kerno.UI.WinUI;

/// <summary>
/// The floating work area (a raised sheet with Windows 11 corners, a soft shadow and a thin stroke) and the colours of the
/// page tabs (each tab shows its page's colour; the active one joins the sheet seamlessly).
/// </summary>
public sealed partial class MainWindow
{
    public const double WorkAreaRadius = 8;
    private ContentPresenter? _sheet;

    /// <summary>
    /// The content area of the tab view becomes the raised sheet: 8 DIP corners like the window, a 1 DIP rim (a hair of light in
    /// the dark theme, a soft contour in the light one) on its sides and bottom (the top edge stays open, so the active tab
    /// flows into it without a seam) and a rounded composition clip for the page inside. Its elevation is a layered composition
    /// shadow behind it (<see cref="UpdateSheetShadow"/>). There is no Z translation any more: nothing about the sheet can move
    /// pixels away from the place XAML hit-tests.
    /// </summary>
    private void SetUpWorkAreaSheet()
    {
        if (_sheet is not null) return;
        _sheet = Descendants(PageTabs).OfType<ContentPresenter>().FirstOrDefault(c => c.Name == "TabContentPresenter");
        if (_sheet is null) return;
        _sheet.CornerRadius = SheetCorners;
        _sheet.BorderThickness = new Thickness(0);
        var dark = RootGrid.ActualTheme == ElementTheme.Dark;
        PageSurface.SetTheme(dark);
        _sheet.BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        _sheet.Background = PageSurface.Active;
        _sheet.SizeChanged += (_, e) => { ClipSheet(e.NewSize); QueueSheetShadow(); };
        ShadowReceiver.SizeChanged += (_, e) => ClipShadowReceiver(e.NewSize);
        ClipShadowReceiver(new Windows.Foundation.Size(ShadowReceiver.ActualWidth, ShadowReceiver.ActualHeight));
        PageTabs.LayoutUpdated += (_, _) => { QueueSheetShadow(); QueueTabGeometry(); };
        ViewModel.Tabs.CollectionChanged += (_, _) => QueueTabGeometry();
        ClipSheet(new Windows.Foundation.Size(_sheet.ActualWidth, _sheet.ActualHeight));
        QueueSheetShadow();
    }

    /// <summary>Keeps the sheet's DropShadow inside the work area margins and 8 DIP splitter gap so it never bleeds onto the sidebar or footer card.</summary>
    private void ClipShadowReceiver(Windows.Foundation.Size size)
    {
        if (size.Width <= 0 || size.Height <= 0) return;
        ShadowReceiver.Clip = new RectangleGeometry
        {
            Rect = new Windows.Foundation.Rect(-8, -8, size.Width + 16, size.Height + 16)
        };
    }

    // ------------------------------------------------------------------ elevation

    private Microsoft.UI.Composition.ContainerVisual? _shadowRoot;
    private readonly List<ShadowCaster> _shadowCasters = [];
    private bool _shadowQueued;
    private Windows.Foundation.Rect _lastSheetRect, _lastTabRect;
    private Color _lastShadowFill;
    private bool _lastShadowDark;

    /// <summary>One shadow layer: a sprite under the sheet and one under the active tab, both casting the same drop shadow.</summary>
    private sealed record ShadowCaster(Microsoft.UI.Composition.SpriteVisual Sheet, Microsoft.UI.Composition.SpriteVisual Tab,
        Microsoft.UI.Composition.DropShadow SheetShadow, Microsoft.UI.Composition.DropShadow TabShadow, Microsoft.UI.Composition.CompositionColorBrush Fill);

    /// <summary>The casters sit this far inside the rounded sheet, so their square corners never show past its 8 DIP corners.</summary>
    private const float ShadowInset = 3f;

    private void QueueSheetShadow()
    {
        if (_shadowQueued || _windowClosed) return;
        _shadowQueued = true;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => { _shadowQueued = false; if (!_windowClosed) UpdateSheetShadow(); });
    }

    /// <summary>The (opacity, blur radius, offset Y) of the sheet's diffused ambient halo and key shadow.</summary>
    internal static (float Opacity, float Blur, float OffsetY)[] ShadowSpecs(bool dark) => dark
        ? [(0.18f, 48f, 0f), (0.34f, 42f, 8f)]
        : [(0.05f, 44f, 0f), (0.10f, 36f, 6f)];

    /// <summary>The active tab's shadow: a soft, low-contrast contact shadow blending smoothly into the sheet halo.</summary>
    internal static (float Opacity, float Blur, float OffsetY)[] TabShadowSpecs(bool dark) => dark
        ? [(0.10f, 16f, 0f), (0.18f, 10f, 2f)]
        : [(0.03f, 14f, 0f), (0.06f, 8f, 1f)];

    /// <summary>The sheet's corners: the top-left one is always square (the first tab's left side and the sheet's left side are one line).</summary>
    internal static CornerRadius SheetCorners => new(0, WorkAreaRadius, WorkAreaRadius, WorkAreaRadius);

    /// <summary>
    /// The active tab and the sheet are one raised layer, above the sidebar, the chrome and the inactive tabs: two drop shadows of
    /// the same silhouette (the sheet plus the active tab) sit behind it, a directional key shadow (6 DIP down) and a wide soft
    /// ambient halo. Dark theme: deep; light theme: airy (see <see cref="ShadowSpecs"/>). The casters are filled with the page
    /// colour and inset a little, so they are always covered by the sheet and only their shadow shows.
    /// </summary>
    private void UpdateSheetShadow()
    {
        if (_sheet is null || _sheet.XamlRoot is null || _sheet.ActualWidth < 1) return;
        try
        {
            var dark = RootGrid.ActualTheme == ElementTheme.Dark;
            var sheet = _sheet.TransformToVisual(ShadowReceiver).TransformBounds(new Windows.Foundation.Rect(0, 0, _sheet.ActualWidth, _sheet.ActualHeight));
            var tab = Windows.Foundation.Rect.Empty;
            if (PageTabs.SelectedItem is { } selected && PageTabs.ContainerFromItem(selected) is TabViewItem item && item.ActualWidth > 0)
                tab = item.TransformToVisual(ShadowReceiver).TransformBounds(new Windows.Foundation.Rect(0, 0, item.ActualWidth, item.ActualHeight + WorkAreaRadius));
            var page = PageSurface.Active.Color;
            PlaceTabPaper(tab.IsEmpty ? tab : new Windows.Foundation.Rect(tab.X, tab.Y, tab.Width, Math.Max(0, tab.Height - WorkAreaRadius)), sheet);
            if (_shadowRoot is not null && sheet == _lastSheetRect && tab == _lastTabRect && dark == _lastShadowDark && page == _lastShadowFill) return;
            _lastSheetRect = sheet; _lastTabRect = tab; _lastShadowDark = dark; _lastShadowFill = page;

            if (_shadowRoot is null)
            {
                var c = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(ShadowReceiver).Compositor;
                _shadowRoot = c.CreateContainerVisual();
                _shadowRoot.RelativeSizeAdjustment = Vector2.One;
                for (var i = 0; i < 2; i++)
                {
                    var fill = c.CreateColorBrush();
                    Microsoft.UI.Composition.SpriteVisual Caster(out Microsoft.UI.Composition.DropShadow shadow)
                    {
                        var v = c.CreateSpriteVisual();
                        v.Brush = fill;
                        shadow = c.CreateDropShadow();
                        shadow.Color = Microsoft.UI.Colors.Black;
                        v.Shadow = shadow;
                        _shadowRoot.Children.InsertAtTop(v);
                        return v;
                    }
                    var sheetCaster = Caster(out var sheetShadow);
                    var tabCaster = Caster(out var tabShadow);
                    _shadowCasters.Add(new ShadowCaster(sheetCaster, tabCaster, sheetShadow, tabShadow, fill));
                }
                Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetElementChildVisual(ShadowReceiver, _shadowRoot);
            }

            var specs = ShadowSpecs(dark);
            var tabSpecs = TabShadowSpecs(dark);
            for (var i = 0; i < _shadowCasters.Count; i++)
            {
                var l = _shadowCasters[i];
                foreach (var (shadow, spec) in new[] { (l.SheetShadow, specs[i]), (l.TabShadow, tabSpecs[i]) })
                {
                    shadow.Opacity = spec.Opacity;
                    shadow.BlurRadius = spec.Blur;
                    shadow.Offset = new Vector3(0, spec.OffsetY, 0);
                }
                l.Fill.Color = page;
                Place(l.Sheet, sheet);
                if (tab.IsEmpty) l.Tab.Size = Vector2.Zero; else Place(l.Tab, tab);
            }
        }
        catch (Exception ex) { Kerno.Core.Diagnostics.Log.Info($"Sheet shadow not available: {ex.Message}"); }
    }

    private static void Place(Microsoft.UI.Composition.SpriteVisual v, Windows.Foundation.Rect r)
    {
        v.Offset = new Vector3((float)r.X + ShadowInset, (float)r.Y + ShadowInset, 0);
        v.Size = new Vector2(Math.Max(0, (float)r.Width - 2 * ShadowInset), Math.Max(0, (float)r.Height - 2 * ShadowInset));
    }

    /// <summary>
    /// The page inside follows the sheet's corners: a rectangle clip with a radius per corner (square top-left, 8 DIP elsewhere), so
    /// the page never shows a rounded notch under the first tab.
    /// </summary>
    private void ClipSheet(Windows.Foundation.Size size)
    {
        if (_sheet is null || size.Width <= 0 || size.Height <= 0) return;
        try
        {
            var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(_sheet);
            var c = visual.Compositor;
            var corners = _sheet.CornerRadius;
            Vector2 R(double v) => v > 0 ? new Vector2((float)v) : Vector2.Zero;
            visual.Clip = c.CreateRectangleClip(0, 0, (float)size.Width, (float)size.Height,
                R(corners.TopLeft), R(corners.TopRight), R(corners.BottomRight), R(corners.BottomLeft));
        }
        catch (Exception ex) { Kerno.Core.Diagnostics.Log.Info($"Rounded clip not available: {ex.Message}"); }
    }

    // ------------------------------------------------------------------ tab colours

    private readonly Dictionary<TabViewItem, PageTabViewModel> _tabItems = [];
    private readonly HashSet<Path> _hookedSelectedPaths = [];
    private static readonly SolidColorBrush ClearBrush = new(Microsoft.UI.Colors.Transparent);

    /// <summary>
    /// SelectedBackgroundPath uses <c>x:Load="False"</c> in WinUI's TabViewItem template, so it does not exist until a tab has been
    /// selected at least once. Hooking it lazily ensures tabs that start inactive still get the live surface fill as soon as they load.
    /// </summary>
    private Path? EnsureSelectedPathHooked(TabViewItem item)
    {
        if (Descendants(item).OfType<Path>().FirstOrDefault(p => p.Name == "SelectedBackgroundPath") is not { } path) return null;
        if (_hookedSelectedPaths.Add(path))
            path.RegisterPropertyChangedCallback(Shape.FillProperty, (_, _) => KeepSelectedFill(path));
        KeepSelectedFill(path);
        return path;
    }

    /// <summary>
    /// Hooks a tab item. The active tab is painted with <see cref="PageSurface.Active"/>, the same brush instance as the sheet and
    /// the page, with nothing drawn over it in any selected state. WinUI's template puts the inactive-tab tint
    /// (<c>TabViewItemHeaderBackground</c>) on the tab's container in the Selected / PointerOverSelected / PressedSelected states,
    /// on top of the selected fill: that is why the active tab used to look a shade lighter than the page. Kerno therefore keeps that
    /// resource transparent and paints the inactive tint as the item's own background, which only the Normal state shows.
    /// </summary>
    private void HookTabColour(TabViewItem item)
    {
        if (item.DataContext is not PageTabViewModel tab || _tabItems.ContainsKey(item)) return;
        _tabItems[item] = tab;
        PropertyChangedEventHandler onChange = (_, e) =>
        {
            if (e.PropertyName is nameof(PageTabViewModel.Palette) or nameof(PageTabViewModel.Background)) ApplyTabColour(item, tab);
            // a new, replaced, moved or removed cover shows on the tab at once
            else if (e.PropertyName is nameof(PageTabViewModel.Cover) or nameof(PageTabViewModel.CoverImagePath) or nameof(PageTabViewModel.CoverOffset))
            {
                if (_tabCovers.TryGetValue(item, out var existing)) existing.PathFill = null;
                ApplyTabCover(item, tab);
                ApplySheetColour();
                QueueSheetShadow();
            }
        };
        HookTabCover(item);
        tab.PropertyChanged += onChange;
        item.Unloaded += (_, _) =>
        {
            tab.PropertyChanged -= onChange;
            _tabItems.Remove(item);
            if (Descendants(item).OfType<Path>().FirstOrDefault(p => p.Name == "SelectedBackgroundPath") is { } p) _hookedSelectedPaths.Remove(p);
        };
        EnsureSelectedPathHooked(item);
        if (TabContainerOf(item) is { } container)
        {
            container.RegisterPropertyChangedCallback(Panel.BackgroundProperty, (_, _) => KeepContainerClear(item, container));
            item.RegisterPropertyChangedCallback(Microsoft.UI.Xaml.Controls.Primitives.SelectorItem.IsSelectedProperty, (_, _) =>
            {
                KeepContainerClear(item, container);
                EnsureSelectedPathHooked(item);
            });
        }
        ApplyTabColour(item, tab);
        QueueTabGeometry();
        // a new tab grows in from the strip (a XAML scale: its close button is clickable at once)
        if (_tabsReady) Helpers.Motion.Grow(item, 0.7, 1, new Windows.Foundation.Point(0, 0.5));
    }

    private static Grid? TabContainerOf(TabViewItem item) => Descendants(item).OfType<Grid>().FirstOrDefault(g => g.Name == "TabContainer");

    private static readonly string[] TabStates = ["", "PointerOver", "Pressed", "Selected"];

    /// <summary>
    /// Inactive tabs: a soft tint (of the page colour for coloured pages), a little stronger under the pointer; opaque without
    /// transparency. The active tab: the shared page surface. The brushes go into the tab's own resources (the template's visual
    /// states read them) and a quick theme flip makes the states pick them up.
    /// </summary>
    private void ApplyTabColour(TabViewItem item, PageTabViewModel tab)
    {
        var palette = tab.Palette;
        var opaque = ViewModel.Appearance.DisableTransparency;
        var dark = RootGrid.ActualTheme == ElementTheme.Dark;
        foreach (var state in TabStates) item.Resources.Remove("TabViewItemHeaderBackground" + state);
        item.Resources.Remove("TabViewSelectedItemHeaderMargin");
        Brush inactive, hover;
        if (palette is not null)
        {
            // tabs are told apart from the sheet by colour only: keep the inactive tint at least 5 % OKLCH lightness away from the page
            var tint = ChromeSeparation.Separate(palette.InactiveTab, palette.Background, dark);
            var alpha = opaque ? (byte)255 : (byte)225;
            inactive = new SolidColorBrush(Color.FromArgb(alpha, tint.R, tint.G, tint.B));
            var lch = Kerno.Core.Theming.ColorSpace.ToOklch(tint);
            var hoverRgb = Kerno.Core.Theming.ColorSpace.ToRgb(lch with { L = Math.Clamp(lch.L + (dark ? 0.04 : -0.03), 0, 1) });
            hover = new SolidColorBrush(Color.FromArgb(alpha, hoverRgb.R, hoverRgb.G, hoverRgb.B));
        }
        else if (opaque)
        {
            var page = PageSurface.DefaultColor(dark);
            var chrome = ChromeSeparation.Compute(new Rgb(SolidBase(dark).R, SolidBase(dark).G, SolidBase(dark).B), new Rgb(page.R, page.G, page.B), dark);
            inactive = new SolidColorBrush(ToColor(chrome.InactiveTab));
            hover = new SolidColorBrush(ToColor(chrome.InactiveTabHover));
        }
        else
        {
            // the same values as KernoInactiveTabBackground(PointerOver) in App.xaml, for the theme this window really shows
            inactive = new SolidColorBrush(dark ? Color.FromArgb(0x1F, 255, 255, 255) : Color.FromArgb(0x59, 255, 255, 255));
            hover = new SolidColorBrush(dark ? Color.FromArgb(0x33, 255, 255, 255) : Color.FromArgb(0x99, 255, 255, 255));
        }
        item.Resources["TabViewItemHeaderBackground"] = ClearBrush; // what the selected states put over the selected fill
        item.Resources["TabViewItemHeaderBackgroundPointerOver"] = Helpers.ThemeResolver.CloneBrush(hover);
        item.Resources["TabViewItemHeaderBackgroundPressed"] = Helpers.ThemeResolver.CloneBrush(hover);
        item.Resources["TabViewItemHeaderBackgroundSelected"] = PageSurface.Active;

        // Guarantee WCAG contrast on tab title, icon, and close button across Light/Dark themes, colored pages, and Zen top-bar gradients.
        Brush inactiveFg, selectedFg;
        if (palette is not null)
        {
            var inactiveRgb = ChromeSeparation.Separate(palette.InactiveTab, palette.Background, dark);
            inactiveFg = Helpers.ThemeResolver.ToBrush(Wcag.BestTextColor(inactiveRgb));
            selectedFg = Helpers.ThemeResolver.ToBrush(Wcag.BestTextColor(palette.Background));
        }
        else
        {
            inactiveFg = _topCenterPalette is { } zen
                ? Helpers.ThemeResolver.ToBrush(zen.PrimaryText)
                : Helpers.ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);
            selectedFg = Helpers.ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
        }
        item.Resources["TabViewItemHeaderForeground"] = Helpers.ThemeResolver.CloneBrush(inactiveFg);
        item.Resources["TabViewItemIconForeground"] = Helpers.ThemeResolver.CloneBrush(inactiveFg);
        item.Resources["TabViewItemHeaderCloseButtonForeground"] = Helpers.ThemeResolver.CloneBrush(inactiveFg);
        item.Resources["TabViewItemHeaderForegroundSelected"] = Helpers.ThemeResolver.CloneBrush(selectedFg);
        item.Resources["TabViewItemIconForegroundSelected"] = Helpers.ThemeResolver.CloneBrush(selectedFg);
        item.Resources["TabViewItemHeaderSelectedCloseButtonForeground"] = Helpers.ThemeResolver.CloneBrush(selectedFg);
        item.Resources["TabViewItemHeaderForegroundPointerOver"] = Helpers.ThemeResolver.CloneBrush(selectedFg);
        item.Resources["TabViewItemIconForegroundPointerOver"] = Helpers.ThemeResolver.CloneBrush(selectedFg);
        item.Resources["TabViewItemHeaderPointerOverCloseButtonForeground"] = Helpers.ThemeResolver.CloneBrush(selectedFg);
        item.Resources["TabViewItemHeaderForegroundPressed"] = Helpers.ThemeResolver.CloneBrush(selectedFg);
        item.Resources["TabViewItemHeaderPressedCloseButtonForeground"] = Helpers.ThemeResolver.CloneBrush(selectedFg);

        // the first tab's selected container does not reach 1 DIP past its left edge, and sits flush (0 bottom gap) onto the sheet
        if (IsFirstTab(tab)) item.Resources["TabViewSelectedItemHeaderMargin"] = new Thickness(0, 0, -1, 0);
        item.Background = inactive;
        var targetTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
        item.RequestedTheme = dark ? ElementTheme.Light : ElementTheme.Dark;
        item.RequestedTheme = targetTheme;
        if (tab.Cover is null)
        {
            var fg = ReferenceEquals(tab, ViewModel.SelectedTab) ? selectedFg : inactiveFg;
            item.Foreground = fg;
            SetTabTextForeground(item, fg);
        }
        EnsureSelectedPathHooked(item);
        if (TabContainerOf(item) is { } container) KeepContainerClear(item, container);
        CollapseTabBottomBorder(item);
        Helpers.Toolbar.CalmFocus(item);
        ApplyTabCover(item, tab);
        UpdateCompactTabHeader(item);
        if (ReferenceEquals(tab, ViewModel.SelectedTab)) ApplySheetColour();
    }

    private static void CollapseTabBottomBorder(TabViewItem item)
    {
        foreach (var line in Descendants(item).OfType<Border>().Where(b => b.Name == "BottomBorderLine"))
            line.Visibility = Visibility.Collapsed;
    }

    private bool IsFirstTab(PageTabViewModel tab) => ViewModel.Tabs.Count > 0 && ReferenceEquals(ViewModel.Tabs[0], tab);

    private bool _settingFill;

    private void KeepSelectedFill(Path path)
    {
        // a covered active tab's fill is its cover piece (MainWindow.TabCover.cs); every other selected fill is the page surface
        var want = _coverPathFills.TryGetValue(path, out var cover) ? cover : PageSurface.Active;
        if (_settingFill || ReferenceEquals(path.Fill, want)) return;
        _settingFill = true;
        try { path.Fill = want; }
        finally { _settingFill = false; }
    }

    /// <summary>
    /// Nothing over the active tab's fill: container stays transparent while selected, and restores its template-driven
    /// inactive fill as soon as deselected so all inactive uncolored tabs always render identically.
    /// </summary>
    private void KeepContainerClear(TabViewItem item, Grid container)
    {
        if (_settingFill) return;
        _settingFill = true;
        try
        {
            if (item.IsSelected)
            {
                if (container.Background is not SolidColorBrush { Color.A: 0 }) container.Background = ClearBrush;
            }
            else if (container.ReadLocalValue(Panel.BackgroundProperty) != DependencyProperty.UnsetValue)
            {
                container.ClearValue(Panel.BackgroundProperty);
            }
        }
        finally { _settingFill = false; }
    }

    /// <summary>The selected page's colour paints the shared surface brush: the active tab, the sheet, the page, the empty state.</summary>
    private void ApplySheetColour()
    {
        var dark = RootGrid.ActualTheme == ElementTheme.Dark;
        PageSurface.SetTheme(dark);
        PageSurface.SetActive(ViewModel.SelectedTab?.Palette, dark);
        EmptyPageSurface.Background = PageSurface.Active;
        foreach (var (item, tab) in _tabItems)
        {
            if (TabContainerOf(item) is { } container) KeepContainerClear(item, container);
            EnsureSelectedPathHooked(item);
            if (tab.Cover is null)
            {
                var isSelected = ReferenceEquals(tab, ViewModel.SelectedTab);
                var fgKey = isSelected ? "TabViewItemHeaderForegroundSelected" : "TabViewItemHeaderForeground";
                if (item.Resources.TryGetValue(fgKey, out var bObj) && bObj is Brush fgBrush)
                {
                    item.Foreground = fgBrush;
                    SetTabTextForeground(item, fgBrush);
                }
            }
        }
        RefreshTabCovers(); // the active tab shows its cover at full strength, the others under the veil
        QueueSheetShadow();
        QueueTabGeometry();
        if (_sheet is null) return;
        _sheet.BorderThickness = new Thickness(0);
        _sheet.BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        if (!ReferenceEquals(_sheet.Background, PageSurface.Active)) _sheet.Background = PageSurface.Active;
    }

    private void RefreshAllTabColours()
    {
        foreach (var (item, tab) in _tabItems.ToList()) ApplyTabColour(item, tab);
        ApplySheetColour();
    }

    // ------------------------------------------------------------------ the first tab sits flush with the sheet

    private bool _geometryQueued, _tabsReady;
    private PageTabViewModel? _firstTab;

    private void QueueTabGeometry()
    {
        if (_geometryQueued || _windowClosed) return;
        _geometryQueued = true;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _geometryQueued = false;
            if (_windowClosed) return;
            try { UpdateTabGeometry(); }
            catch (Exception ex) { Kerno.Core.Diagnostics.Log.Info($"Tab geometry not updated: {ex.Message}"); }
        });
    }

    /// <summary>
    /// The left edge of the first tab (whichever page it shows) is exactly the left edge of the sheet: the tab list is shifted by
    /// what the template puts before it (a 2 DIP minimum column and padding). The sheet's top-left corner is always square, so the
    /// first tab's left side and the sheet's left side are one straight line whichever tab is active. The selected fill's outward
    /// bottom-left curve is clipped away on the first tab (it would stick out past the sheet).
    /// </summary>
    private void UpdateTabGeometry()
    {
        if (_sheet is null || _sheet.XamlRoot is null) return;
        _tabList ??= Descendants(PageTabs).OfType<ListView>().FirstOrDefault(l => l.Name == "TabListView");
        var first = ViewModel.Tabs.FirstOrDefault();
        if (!ReferenceEquals(first, _firstTab))
        {
            // the first tab changed (closed, reordered, a tab opened before it): its selected-state margin follows
            var old = _firstTab;
            _firstTab = first;
            foreach (var (item, tab) in _tabItems.ToList())
                if (ReferenceEquals(tab, old) || ReferenceEquals(tab, first)) ApplyTabColour(item, tab);
        }
        var firstItem = first is null ? null : PageTabs.ContainerFromItem(first) as TabViewItem;
        SetUpTabScroll();
        FlushTabStripStart();
        foreach (var item in _tabItems.Keys)
        {
            if (EnsureSelectedPathHooked(item) is not { } path) continue;
            var isFirst = ReferenceEquals(item, firstItem);
            if (isFirst && path.Clip is null) path.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(4, -1000, 100000, 100000) };
            else if (!isFirst && path.Clip is not null) path.Clip = null;
        }
        // the top-left corner is square for good, whichever tab is active (no notch between the first tab and the sheet)
        if (_sheet.CornerRadius != SheetCorners)
        {
            _sheet.CornerRadius = SheetCorners;
            ClipSheet(new Windows.Foundation.Size(_sheet.ActualWidth, _sheet.ActualHeight));
        }
        // for tests and diagnostics: the sheet's corners (top-left, top-right, bottom-right, bottom-left)
        var c = _sheet.CornerRadius;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(PageTabs, FormattableString.Invariant($"sheetCorners={c.TopLeft},{c.TopRight},{c.BottomRight},{c.BottomLeft}"));
        PlaceTabCovers();
        _tabsReady = true;
    }

    /// <summary>
    /// WinUI's tab strip starts several DIPs in from the tab view's left edge. The first tab is brought flush with the
    /// sheet's left edge by measuring its live offset and shifting the tab list accordingly.
    /// </summary>
    private void FlushTabStripStart()
    {
        if (_tabList is null || ViewModel.Tabs.FirstOrDefault() is not { } first || PageTabs.ContainerFromItem(first) is not TabViewItem item
            || item.ActualWidth <= 0 || _sheet is null || RootGrid.FlowDirection != FlowDirection.LeftToRight) return;
        // When the tab strip is horizontally scrolled, Tabs[0] shifts left inside ScrollContentPresenter; never fight the scroll offset with Margin.Left.
        if (_tabScroller is { HorizontalOffset: > 0.5 }) return;
        var x = item.TransformToVisual(_sheet).TransformPoint(new Windows.Foundation.Point(0, 0)).X;
        if (Math.Abs(x) <= 0.1) return;
        var m = _tabList.Margin;
        _tabList.Margin = new Thickness(m.Left - x, m.Top, m.Right, m.Bottom);
    }

    /// <summary>For the UI tests: the sheet's corners and the first tab's offset from the sheet's left edge (DIP).</summary>
    internal (CornerRadius Corners, double FirstTabOffset)? SheetGeometry()
    {
        if (_sheet is null || ViewModel.Tabs.FirstOrDefault() is not { } first || PageTabs.ContainerFromItem(first) is not TabViewItem item) return null;
        return (_sheet.CornerRadius, item.TransformToVisual(_sheet).TransformPoint(new Windows.Foundation.Point(0, 0)).X);
    }

    // ------------------------------------------------------------------ paper over the active tab

    /// <summary>
    /// With Settings → Appearance → "Paper effect on the page" the active tab carries the same faint texture as the page under it,
    /// continuing its tile grid, so the tab and the page read as one sheet of paper.
    /// </summary>
    private void PlaceTabPaper(Windows.Foundation.Rect tab, Windows.Foundation.Rect sheet)
    {
        // a cover on the active tab replaces the paper there (it comes back with the usual look when the cover is removed)
        var on = ViewModel.Settings.PaperTexture && !tab.IsEmpty && tab.Width > 0 && sheet.Y > tab.Y && ViewModel.SelectedTab is not { HasCover: true };
        TabPaper.IsOn = on;
        if (!on) return;
        TabPaper.Margin = new Thickness(tab.X, tab.Y, 0, 0);
        TabPaper.Width = tab.Width;
        TabPaper.Height = sheet.Y - tab.Y;
        TabPaper.SetPhase(tab.X - sheet.X, tab.Y - sheet.Y);
    }
}
