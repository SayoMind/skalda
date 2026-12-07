using System.ComponentModel;
using System.Numerics;
using Skalda.Core.Theming;
using Skalda.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Path = Microsoft.UI.Xaml.Shapes.Path;
using Skalda.UI.WinUI.Helpers;
using Windows.UI;

namespace Skalda.UI.WinUI;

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
        var initialCorners = EffectiveSheetCorners();
        _sheet.CornerRadius = initialCorners;
        _sheet.BorderThickness = new Thickness(0);
        var dark = RootGrid.ActualTheme == ElementTheme.Dark;
        PageSurface.SetTheme(dark);
        _sheet.BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        _sheet.Background = PageSurface.Active;
        PageHost.CornerRadius = initialCorners;
        EmptyPageSurface.BorderThickness = new Thickness(0);
        EmptyPageSurface.BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        _sheet.SizeChanged += (_, e) => { ClipSheet(e.NewSize); QueueSheetShadow(); };
        ShadowReceiver.SizeChanged += (_, e) => ClipShadowReceiver(e.NewSize);
        ClipShadowReceiver(new Windows.Foundation.Size(ShadowReceiver.ActualWidth, ShadowReceiver.ActualHeight));
        PageTabs.SizeChanged += (_, _) => { QueueSheetShadow(); QueueTabGeometry(); };
        ViewModel.Tabs.CollectionChanged += (_, _) => QueueTabGeometry();
        ClipSheet(new Windows.Foundation.Size(_sheet.ActualWidth, _sheet.ActualHeight));
        ClipPageHost(new Windows.Foundation.Size(PageHost.ActualWidth, PageHost.ActualHeight));
        SyncSheetCorners();
        QueueSheetShadow();
    }

    /// <summary>
    /// Confines DropShadow to X &gt;= 0 (protecting the left 8 DIP ShellOuterGap and sidebar plates from any dark smudge)
    /// and Y &gt;= 60 (below the tab strip), while extending across the bottom and right 8 DIP ShellOuterGap margins.
    /// </summary>
    private void ClipShadowReceiver(Windows.Foundation.Size size)
    {
        if (size.Width <= 0 || size.Height <= 0) return;
        ShadowReceiver.Clip = new RectangleGeometry
        {
            Rect = new Windows.Foundation.Rect(0, 60, size.Width + 36, Math.Max(0, size.Height - 24))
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

    /// <summary>Horizontal 4 DIP caster inset (3–4 DIP spec) keeps lateral blur away from the left ShellOuterGap and inside 8 DIP corners.</summary>
    internal const float ShadowHorizontalInset = 4f;
    private const float ShadowTopInset = 4f;
    private const float ShadowBottomInset = 2f;

    private void QueueSheetShadow()
    {
        if (_shadowQueued || _windowClosed) return;
        _shadowQueued = true;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => { _shadowQueued = false; if (!_windowClosed) UpdateSheetShadow(); });
    }

    /// <summary>
    /// Expressive downward floating levitation shadow (Offset = (0, 7), BlurRadius = 28, #000000, Opacity = 0.34 Dark / 0.15 Light).
    /// </summary>
    internal static (float Opacity, float Blur, float OffsetY)[] ShadowSpecs(bool dark) => dark
        ? [(0f, 0f, 0f), (0.34f, 28f, 7f)]
        : [(0f, 0f, 0f), (0.15f, 28f, 7f)];

    /// <summary>Active tabs join the sheet purely via exact surface continuity, without lateral tab halos.</summary>
    internal static (float Opacity, float Blur, float OffsetY)[] TabShadowSpecs(bool dark) =>
        [(0f, 0f, 0f), (0f, 0f, 0f)];

    /// <summary>Square top-left corner when joined to an active first tab; rounded 8 DIP on all free corners.</summary>
    internal static CornerRadius SheetCorners => new(0, WorkAreaRadius, WorkAreaRadius, WorkAreaRadius);

    internal bool IsFirstTabActiveAtStart() =>
        ViewModel.Tabs.Count > 0
        && ReferenceEquals(ViewModel.SelectedTab, ViewModel.Tabs[0])
        && (_tabScroller is null || _tabScroller.HorizontalOffset <= 0.5);

    internal CornerRadius EffectiveSheetCorners() =>
        IsFirstTabActiveAtStart()
            ? new CornerRadius(0, WorkAreaRadius, WorkAreaRadius, WorkAreaRadius)
            : new CornerRadius(WorkAreaRadius);

    private void SyncSheetCorners()
    {
        var want = EffectiveSheetCorners();
        if (_sheet is not null && _sheet.CornerRadius != want)
        {
            _sheet.CornerRadius = want;
            ClipSheet(new Windows.Foundation.Size(_sheet.ActualWidth, _sheet.ActualHeight));
        }
        if (PageHost.CornerRadius != want)
        {
            PageHost.CornerRadius = want;
            ClipPageHost(new Windows.Foundation.Size(PageHost.ActualWidth, PageHost.ActualHeight));
        }
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(
            PageTabs,
            FormattableString.Invariant($"sheetCorners={want.TopLeft},{want.TopRight},{want.BottomRight},{want.BottomLeft}"));
    }

    /// <summary>
    /// Updates the subtle downward key shadow, synchronized tab paper overlay, and 1 DIP adaptive sheet perimeter contour.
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
                l.SheetShadow.Opacity = specs[i].Opacity;
                l.SheetShadow.BlurRadius = specs[i].Blur;
                l.SheetShadow.Offset = new Vector3(0, specs[i].OffsetY, 0);
                l.TabShadow.Opacity = tabSpecs[i].Opacity;
                l.TabShadow.BlurRadius = tabSpecs[i].Blur;
                l.TabShadow.Offset = new Vector3(0, tabSpecs[i].OffsetY, 0);
                l.Fill.Color = page;
                if (specs[i].Opacity <= 0) l.Sheet.Size = Vector2.Zero; else Place(l.Sheet, sheet);
                if (tabSpecs[i].Opacity <= 0 || tab.IsEmpty) l.Tab.Size = Vector2.Zero; else Place(l.Tab, tab);
            }
        }
        catch (Exception ex) { Skalda.Core.Diagnostics.Log.Info($"Sheet shadow not available: {ex.Message}"); }
    }

    private static void Place(Microsoft.UI.Composition.SpriteVisual v, Windows.Foundation.Rect r)
    {
        v.Offset = new Vector3((float)r.X + ShadowHorizontalInset, (float)r.Y + ShadowTopInset, 0);
        v.Size = new Vector2(
            Math.Max(0, (float)r.Width - 2 * ShadowHorizontalInset),
            Math.Max(0, (float)r.Height - ShadowTopInset - ShadowBottomInset));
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
        catch (Exception ex) { Skalda.Core.Diagnostics.Log.Info($"Rounded clip not available: {ex.Message}"); }
    }

    // ------------------------------------------------------------------ tab colours

    private readonly Dictionary<TabViewItem, PageTabViewModel> _tabItems = [];
    private readonly Dictionary<TabViewItem, PropertyChangedEventHandler> _tabHandlers = [];
    private readonly HashSet<TabViewItem> _hookedTabContainers = [];
    private readonly Dictionary<Path, TabViewItem> _tabPathOwners = [];
    private readonly HashSet<Path> _hookedSelectedPaths = [];
    private static readonly SolidColorBrush ClearBrush = new(Microsoft.UI.Colors.Transparent);

    /// <summary>
    /// SelectedBackgroundPath uses <c>x:Load="False"</c> in WinUI's TabViewItem template, so it does not exist until a tab has been
    /// selected at least once. Hooking it lazily ensures tabs that start inactive still get the live surface fill as soon as they load.
    /// </summary>
    private Path? EnsureSelectedPathHooked(TabViewItem item)
    {
        if (Descendants(item).OfType<Path>().FirstOrDefault(p => p.Name == "SelectedBackgroundPath") is not { } path) return null;
        _tabPathOwners[path] = item;
        if (_hookedSelectedPaths.Add(path))
            path.RegisterPropertyChangedCallback(Shape.FillProperty, (_, _) => KeepSelectedFill(path));
        KeepSelectedFill(path);
        return path;
    }

    private void UnhookTabContainer(TabViewItem item)
    {
        if (_tabItems.Remove(item, out var oldTab) && _tabHandlers.Remove(item, out var handler))
            oldTab.PropertyChanged -= handler;
        RemoveTabCover(item);
        if (Descendants(item).OfType<Path>().FirstOrDefault(p => p.Name == "SelectedBackgroundPath") is { } p)
        {
            _hookedSelectedPaths.Remove(p);
            _tabPathOwners.Remove(p);
            _coverPathFills.Remove(p);
        }
    }

    /// <summary>
    /// Hooks a tab item synchronously and tracks container reuse (<c>DataContextChanged</c>) so recycled or coverless tabs
    /// strictly follow their own <see cref="PageTabViewModel"/> without stale covers or theme accents bleeding through.
    /// </summary>
    private void HookTabColour(TabViewItem item)
    {
        if (_hookedTabContainers.Add(item))
        {
            item.UseLayoutRounding = true;
            if (Descendants(item).OfType<Grid>().FirstOrDefault(g => g.Name == "LayoutRoot") is { } layoutRoot)
                layoutRoot.UseLayoutRounding = true;
            HookTabCover(item);
            item.DataContextChanged += (_, _) => HookTabColour(item);
            item.Unloaded += (_, _) => UnhookTabContainer(item);
            if (TabContainerOf(item) is { } container)
            {
                container.UseLayoutRounding = true;
                container.RegisterPropertyChangedCallback(Panel.BackgroundProperty, (_, _) => KeepContainerClear(item, container));
                container.RegisterPropertyChangedCallback(FrameworkElement.MarginProperty, (_, _) => EnforceFirstTabContainerFlush(item, container));
                item.RegisterPropertyChangedCallback(Microsoft.UI.Xaml.Controls.Primitives.SelectorItem.IsSelectedProperty, (_, _) =>
                {
                    KeepContainerClear(item, container);
                    EnforceFirstTabContainerFlush(item, container);
                    EnsureSelectedPathHooked(item);
                    SyncSheetCorners();
                });
            }
        }

        if (item.DataContext is not PageTabViewModel tab)
        {
            UnhookTabContainer(item);
            return;
        }

        if (_tabItems.TryGetValue(item, out var prevTab))
        {
            if (ReferenceEquals(prevTab, tab))
            {
                EnsureSelectedPathHooked(item);
                if (TabContainerOf(item) is { } cur) KeepContainerClear(item, cur);
                return;
            }
            if (_tabHandlers.Remove(item, out var prevHandler))
                prevTab.PropertyChanged -= prevHandler;
            RemoveTabCover(item);
        }

        var isFreshBind = !_tabItems.ContainsKey(item);
        _tabItems[item] = tab;
        PropertyChangedEventHandler onChange = (_, e) =>
        {
            if (e.PropertyName is nameof(PageTabViewModel.Palette) or nameof(PageTabViewModel.Background)) ApplyTabColour(item, tab);
            else if (e.PropertyName is nameof(PageTabViewModel.Title) or nameof(PageTabViewModel.DisplayTitle))
            {
                UpdateCompactTabHeader(item);
                QueueTabGeometry();
                QueueEnsureActiveTabInView();
            }
            // a new, replaced, moved or removed cover shows on the tab at once
            else if (e.PropertyName is nameof(PageTabViewModel.Cover) or nameof(PageTabViewModel.CoverImagePath) or nameof(PageTabViewModel.CoverOffset))
            {
                if (_tabCovers.TryGetValue(item, out var existing)) existing.PathFill = null;
                ApplyTabCover(item, tab);
                ApplyTabColour(item, tab);
                ApplySheetColour();
                QueueSheetShadow();
            }
        };
        _tabHandlers[item] = onChange;
        tab.PropertyChanged += onChange;

        EnsureSelectedPathHooked(item);
        ApplyTabColour(item, tab);
        QueueTabGeometry();
        UpdateTabAdaptiveBounds();
        // a new tab grows in from the strip (a XAML scale: its close button is clickable at once)
        if (_tabsReady && isFreshBind) Helpers.Motion.Grow(item, 0.7, 1, new Windows.Foundation.Point(0, 0.5));
    }

    private static Grid? TabContainerOf(TabViewItem item) => Descendants(item).OfType<Grid>().FirstOrDefault(g => g.Name == "TabContainer");

    private static readonly string[] TabStates = ["", "PointerOver", "Pressed", "Selected"];

    private static void SetTabThemeResource(TabViewItem item, string key, Brush value) =>
        SetTabThemeValue(item, key, value);

    private static void SetTabThemeValue(TabViewItem item, string key, object value)
    {
        item.Resources[key] = value;
        foreach (var theme in new[] { "Light", "Dark" })
        {
            var rd = item.Resources.ThemeDictionaries.TryGetValue(theme, out var existing) && existing is ResourceDictionary d
                ? d : (ResourceDictionary)(item.Resources.ThemeDictionaries[theme] = new ResourceDictionary());
            rd[key] = value;
        }
    }

    private bool _enforcingTabFlush;

    private void EnforceFirstTabContainerFlush(TabViewItem item, Grid container)
    {
        if (_enforcingTabFlush) return;
        if (!_tabItems.TryGetValue(item, out var tab) || !IsFirstTab(tab)) return;
        var m = container.Margin;
        if (Math.Abs(m.Left) <= 0.001) return;
        _enforcingTabFlush = true;
        try { container.Margin = new Thickness(0, m.Top, m.Right, m.Bottom); }
        finally { _enforcingTabFlush = false; }
    }

    /// <summary>
    /// Enforces deterministic tab coloring:
    /// cover -> cover projection; page background color -> adapted page palette; plain page -> exact ContentSheet fill when active
    /// and uniform neutral tint when inactive.
    /// </summary>
    private void ApplyTabColour(TabViewItem item, PageTabViewModel tab)
    {
        var palette = tab.Palette;
        var opaque = ViewModel.Appearance.DisableTransparency;
        var dark = RootGrid.ActualTheme == ElementTheme.Dark;
        foreach (var state in TabStates)
        {
            var key = "TabViewItemHeaderBackground" + state;
            item.Resources.Remove(key);
            foreach (var rd in item.Resources.ThemeDictionaries.Values.OfType<ResourceDictionary>())
                rd.Remove(key);
        }
        item.Resources.Remove("TabViewSelectedItemHeaderMargin");
        Brush inactive, hover;
        if (palette is not null)
        {
            // tabs are told apart from the sheet by colour only: keep the inactive tint at least 5 % OKLCH lightness away from the page
            var tint = ChromeSeparation.Separate(palette.InactiveTab, palette.Background, dark);
            var alpha = opaque ? (byte)255 : (byte)225;
            inactive = new SolidColorBrush(Color.FromArgb(alpha, tint.R, tint.G, tint.B));
            var lch = Skalda.Core.Theming.ColorSpace.ToOklch(tint);
            var hoverRgb = Skalda.Core.Theming.ColorSpace.ToRgb(lch with { L = Math.Clamp(lch.L + (dark ? 0.04 : -0.03), 0, 1) });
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
            // the same values as SkaldaInactiveTabBackground(PointerOver) in App.xaml, for the theme this window really shows
            inactive = new SolidColorBrush(dark ? Color.FromArgb(0x1F, 255, 255, 255) : Color.FromArgb(0x59, 255, 255, 255));
            hover = new SolidColorBrush(dark ? Color.FromArgb(0x33, 255, 255, 255) : Color.FromArgb(0x99, 255, 255, 255));
        }
        SetTabThemeResource(item, "TabViewItemHeaderBackground", ClearBrush);
        SetTabThemeResource(item, "TabViewItemHeaderBackgroundPointerOver", Helpers.ThemeResolver.CloneBrush(hover));
        SetTabThemeResource(item, "TabViewItemHeaderBackgroundPressed", Helpers.ThemeResolver.CloneBrush(hover));
        SetTabThemeResource(item, "TabViewItemHeaderBackgroundSelected", PageSurface.Active);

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

        // First tab sits structurally at X = 0 inside WorkArea with zero negative left margin on TabContainer
        var selectedMargin = IsFirstTab(tab)
            ? new Thickness(0, 0, -1, 0)
            : new Thickness(-1, 0, -1, 0);
        SetTabThemeValue(item, "TabViewSelectedItemHeaderMargin", selectedMargin);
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
        if (TabContainerOf(item) is { } container)
        {
            KeepContainerClear(item, container);
            EnforceFirstTabContainerFlush(item, container);
        }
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
        // Only genuinely covered tabs may show a cover fill; plain/page-colored active tabs MUST always match ContentSheet (PageSurface.Active).
        var hasCoverOwner = _tabPathOwners.TryGetValue(path, out var owner)
            && _tabItems.TryGetValue(owner, out var tab)
            && tab.HasCover;
        if (!hasCoverOwner) _coverPathFills.Remove(path);
        var want = hasCoverOwner && _coverPathFills.TryGetValue(path, out var cover) ? cover : PageSurface.Active;
        if (_settingFill || ReferenceEquals(path.Fill, want)) return;
        _settingFill = true;
        try { path.Fill = want; }
        finally { _settingFill = false; }
    }

    /// <summary>
    /// On uncovered active tabs, TabContainer itself paints opaque <see cref="PageSurface.Active"/> so chrome gradients behind Row 0
    /// can never bleed through even if SelectedBackgroundPath updates asynchronously; covered active tabs keep TabContainer clear
    /// so SkaldaTabCover renders underneath; deselected tabs clear local overrides to keep inactive uncolored gray uniform.
    /// </summary>
    private void KeepContainerClear(TabViewItem item, Grid container)
    {
        if (_settingFill) return;
        _settingFill = true;
        try
        {
            var covered = _tabItems.TryGetValue(item, out var tab) && tab.HasCover;
            if (!covered)
            {
                foreach (var orphan in container.Children.OfType<Grid>().Where(g => g.Name == "SkaldaTabCover").ToList())
                    container.Children.Remove(orphan);
            }
            if (item.IsSelected)
            {
                var target = covered ? ClearBrush : PageSurface.Active;
                if (!ReferenceEquals(container.Background, target)) container.Background = target;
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
        SyncSheetCorners();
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
            catch (Exception ex) { Skalda.Core.Diagnostics.Log.Info($"Tab geometry not updated: {ex.Message}"); }
        });
    }

    private static RectangleGeometry CreateFirstTabSelectedPathClip() =>
        // SelectedBackgroundPath has Margin="-4,0" in WinUI's template (so path.X = 4 is item.X = 0).
        // With TabViewSelectedItemBorderThickness = 0, clipping path.X < 4 cleanly removes the left outward fillet at item.X = 0.
        new() { Rect = new Windows.Foundation.Rect(4, -1000, 100000, 100000) };

    /// <summary>
    /// Keeps the tab strip and ContentSheet on the exact same structural X = 0 left boundary inside WorkArea (zero negative margins),
    /// clips the first tab's outward bottom-left arc at X = 0, and syncs dynamic top-left sheet rounding.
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
            var isFirst = ReferenceEquals(item, firstItem);
            if (isFirst && TabContainerOf(item) is { } firstContainer)
                EnforceFirstTabContainerFlush(item, firstContainer);
            foreach (var leftArc in Descendants(item).OfType<Path>().Where(p => p.Name == "LeftRadiusRenderArc"))
                leftArc.Visibility = isFirst ? Visibility.Collapsed : leftArc.Visibility;
            if (EnsureSelectedPathHooked(item) is not { } path) continue;
            if (isFirst && path.Clip is null) path.Clip = CreateFirstTabSelectedPathClip();
            else if (!isFirst && path.Clip is not null) path.Clip = null;
        }
        SyncSheetCorners();
        PlaceTabCovers();
        _tabsReady = true;
    }

    /// <summary>
    /// Structurally zeroes WinUI's four internal template spacers (TabContainerGrid.LeftContentColumn MinWidth=2,
    /// TabScrollViewer column 0 MinWidth=2, ScrollContentPresenter Padding=1,0,0,0, and TabsItemsPresenter 4 DIP Header)
    /// so TabListView, ScrollContentPresenter, TabViewItem[0], PageHost, and ContentSheet all share X = 0 with zero negative margins.
    /// </summary>
    private void FlushTabStripStart()
    {
        if (_tabList is null || _sheet is null || RootGrid.FlowDirection != FlowDirection.LeftToRight) return;
        NeutralizeTabStripLeadingInsets();
        if (_tabList.Margin != default)
            _tabList.Margin = new Thickness(0);
    }

    private void NeutralizeTabStripLeadingInsets()
    {
        if (Descendants(PageTabs).OfType<Grid>().FirstOrDefault(g => g.Name == "TabContainerGrid") is { ColumnDefinitions.Count: > 0 } tabContainerGrid)
        {
            tabContainerGrid.ColumnDefinitions[0].MinWidth = 0;
            tabContainerGrid.ColumnDefinitions[0].Width = new GridLength(0);
        }
        if (Descendants(PageTabs).OfType<ContentPresenter>().FirstOrDefault(p => p.Name == "LeftContentPresenter") is { } leftPresenter)
        {
            leftPresenter.Width = 0;
            leftPresenter.Margin = new Thickness(0);
            leftPresenter.Padding = new Thickness(0);
            leftPresenter.Visibility = Visibility.Collapsed;
        }
        if (_tabList is not null)
        {
            var topPad = Skalda.Core.Theming.CoverGeometry.ShellOuterGap;
            var wantPad = new Thickness(0, topPad, 0, 0);
            if (_tabList.Padding != wantPad) _tabList.Padding = wantPad;
        }
        if (_tabScroller is not null)
        {
            if (_tabScrollContent is not null)
            {
                if (_tabScrollContent.Padding != default) _tabScrollContent.Padding = new Thickness(0);
                if (_tabScrollContent.Margin != default) _tabScrollContent.Margin = new Thickness(0);
                if (VisualTreeHelper.GetParent(_tabScrollContent) is Grid { ColumnDefinitions.Count: > 0 } scrollGrid)
                {
                    scrollGrid.ColumnDefinitions[0].MinWidth = 0;
                    scrollGrid.ColumnDefinitions[0].Width = new GridLength(0);
                }
            }
            if (Descendants(_tabScroller).OfType<ItemsPresenter>().FirstOrDefault() is { } presenter)
            {
                var wantPad = new Thickness(0, Skalda.Core.Theming.CoverGeometry.ShellOuterGap, 0, 0);
                if (presenter.Padding != wantPad) presenter.Padding = wantPad;
                if (presenter.Margin != default) presenter.Margin = new Thickness(0);
                if (presenter.Header is FrameworkElement hdr)
                {
                    hdr.Width = 0;
                    hdr.MinWidth = 0;
                    hdr.MaxWidth = 0;
                    hdr.Visibility = Visibility.Collapsed;
                }
                if (presenter.Header is not null) presenter.Header = null;
                foreach (var lb in Descendants(presenter).OfType<Border>().Where(b => b.Name == "LeftBottomBorderLine"))
                {
                    lb.Width = 0;
                    lb.Visibility = Visibility.Collapsed;
                }
            }
        }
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
        var clampedX = Math.Max(sheet.X, tab.X);
        var clampedW = Math.Max(0, tab.Right - clampedX);
        TabPaper.Margin = new Thickness(clampedX, tab.Y, 0, 0);
        TabPaper.Width = clampedW;
        TabPaper.Height = sheet.Y - tab.Y;
        TabPaper.SetPhase(clampedX - sheet.X, tab.Y - sheet.Y);
    }
}
