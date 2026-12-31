using System.ComponentModel;
using System.Numerics;
using Skalda.Core.Theming;
using Skalda.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Skalda.UI.WinUI.Helpers;
using Windows.UI;

namespace Skalda.UI.WinUI;

/// <summary>
/// Monolithic floating work area (<c>ContentSheet</c> + active tab spine):
/// unified <see cref="CoverGeometry.ShellCornerRadius"/> (10 DIP), zero sharp corner triangles on tab spines,
/// 100% identical inactive tab coloring across previously-selected and never-selected tabs, synchronous startup
/// alignment at X = 0 without entrance slide/jump, and clean downward composition DropShadow.
/// </summary>
public sealed partial class MainWindow
{
    public const double WorkAreaRadius = CoverGeometry.ShellCornerRadius;
    /// <summary>Downward Index Card Stack tail (DIP) extending every tab spine behind opaque <see cref="PageHost"/> (> <see cref="WorkAreaRadius"/>).</summary>
    internal const double TabTailHeight = 16;
    private ContentPresenter? _sheet;
    private bool _workAreaSheetHooked;

    /// <summary>
    /// Synchronously applies PageTabs and TabListView templates before frame 1, disables built-in WinUI entrance/reposition
    /// animations that caused the leftmost tab to fly right at startup, and zeroes internal leading spacers at X = 0.
    /// </summary>
    private void PrepareTabStripBeforeFirstFrame()
    {
        PageTabs.ApplyTemplate();
        _tabList ??= Descendants(PageTabs).OfType<ListView>().FirstOrDefault(l => l.Name == "TabListView");
        if (_tabList is not null)
        {
            if (_tabList.ItemContainerTransitions is not { Count: 0 })
                _tabList.ItemContainerTransitions = new Microsoft.UI.Xaml.Media.Animation.TransitionCollection();
            _tabList.Transitions = null;
            _tabList.ApplyTemplate();
        }
        SetUpWorkAreaSheet();
        SetUpTabScroll();
        NeutralizeTabStripLeadingInsets();
    }

    private void SetUpWorkAreaSheet()
    {
        if (_workAreaSheetHooked) return;
        _sheet ??= Descendants(PageTabs).OfType<ContentPresenter>().FirstOrDefault(c => c.Name == "TabContentPresenter");
        if (_sheet is null) return;
        _workAreaSheetHooked = true;
        ShellLayer.UseLayoutRounding = true;
        WorkArea.UseLayoutRounding = true;
        PageTabs.UseLayoutRounding = true;
        PageHost.UseLayoutRounding = true;
        // TabContentPresenter stays visible-but-transparent inside PageTabs (ZIndex = 1) so PageTabs's layout/UIA height
        // still spans WorkArea while PageHost (ZIndex = 2, Y = 60) acts as the sole opaque front sheet.
        _sheet.Visibility = Visibility.Visible;
        _sheet.IsHitTestVisible = false;
        _sheet.Background = ClearBrush;
        _sheet.BorderThickness = new Thickness(0);
        _sheet.BorderBrush = ClearBrush;

        var initialCorners = EffectiveSheetCorners();
        var dark = IsResolvedDark;
        PageSurface.SetTheme(dark);
        PageHost.CornerRadius = initialCorners;
        PageHost.BorderThickness = new Thickness(0);
        PageHost.BorderBrush = ClearBrush;
        PageHost.Background = PageSurface.Active;
        EmptyPageSurface.CornerRadius = new CornerRadius(WorkAreaRadius);
        EmptyPageSurface.BorderThickness = new Thickness(0);
        EmptyPageSurface.BorderBrush = ClearBrush;
        EmptyPageSurface.Background = PageSurface.Active;
        TabPaper.SetTopCornerRadius(WorkAreaRadius);

        PageHost.SizeChanged += (_, _) => QueueSheetShadow();
        WorkArea.SizeChanged += (_, e) => ClipPageTabsToWorkArea(e.NewSize);
        ClipPageTabsToWorkArea(new Windows.Foundation.Size(WorkArea.ActualWidth, WorkArea.ActualHeight));
        ShadowReceiver.SizeChanged += (_, e) => ClipShadowReceiver(e.NewSize);
        ClipShadowReceiver(new Windows.Foundation.Size(ShadowReceiver.ActualWidth, ShadowReceiver.ActualHeight));
        PageTabs.SizeChanged += (_, _) => { QueueSheetShadow(); QueueTabGeometry(); };
        ViewModel.Tabs.CollectionChanged += TabsGeometryChanged;
        ClipPageHost(new Windows.Foundation.Size(PageHost.ActualWidth, PageHost.ActualHeight));
        SyncSheetCorners();
        QueueSheetShadow();
    }

    /// <summary>
    /// Strictly clips PageTabs (including all +16 DIP tab tails) horizontally to [0, WorkArea.ActualWidth]
    /// so no pixel of any tab spine or tail can ever protrude outside [ContentSheet.Left, ContentSheet.Right].
    /// </summary>
    private void ClipPageTabsToWorkArea(Windows.Foundation.Size size)
    {
        if (size.Width <= 0 || size.Height <= 0) return;
        PageTabs.Clip = new RectangleGeometry
        {
            Rect = new Windows.Foundation.Rect(0, 0, size.Width, size.Height)
        };
    }

    /// <summary>
    /// Clips the Tier-1 workspace DropShadow host so the left ambient/key shadow fades naturally across the 8 DIP ShellOuterGap
    /// corridor left of ContentSheet without sharp cutoff at X = WorkArea.Left, while keeping LeftActivityRail itself clean.
    /// </summary>
    private void ClipShadowReceiver(Windows.Foundation.Size size)
    {
        if (size.Width <= 0 || size.Height <= 0) return;
        var rtl = RootGrid.FlowDirection == FlowDirection.RightToLeft;
        var leftClear = rtl ? 0.0 : RailWidth;
        var width = Math.Max(0, size.Width - RailWidth);
        ShadowReceiver.Clip = new RectangleGeometry
        {
            Rect = new Windows.Foundation.Rect(leftClear, 4, rtl ? width : width + 32, Math.Max(0, size.Height + 24))
        };
    }

    // ------------------------------------------------------------------ elevation

    private Microsoft.UI.Composition.ContainerVisual? _shadowRoot;
    private readonly List<ShadowCaster> _shadowCasters = [];
    private bool _shadowQueued;
    private Windows.Foundation.Rect _lastSheetRect, _lastTabRect;
    private CornerRadius _lastShadowCorners;
    private bool _lastShadowDark, _lastCovered;
    private Helpers.HeaderShadow? _headerShadow;
    private ScrollViewer? _paperScroller;

    private sealed record ShadowCaster(
        Microsoft.UI.Composition.SpriteVisual Sheet,
        Microsoft.UI.Composition.SpriteVisual Tab,
        Microsoft.UI.Composition.DropShadow SheetShadow,
        Microsoft.UI.Composition.DropShadow TabShadow);

    // The paper uses a transparent rectangular caster. The header uses its shared mask.
    internal const float ShadowHorizontalInset = 4.0f;
    private const float ShadowTopInset = 4.5f;
    private const float ShadowBottomInset = 4.0f;

    private void QueueSheetShadow()
    {
        if (_shadowQueued || _windowClosed) return;
        _shadowQueued = true;
        CompositionTarget.Rendering += BeforeFrame;
        void BeforeFrame(object? sender, object args)
        {
            CompositionTarget.Rendering -= BeforeFrame;
            _shadowQueued = false;
            if (!_windowClosed) UpdateSheetShadow();
        }
    }

    /// <summary>
    /// Two-layer Tier-1 workspace levitation DropShadow behind ContentSheet:
    /// Layer 0 = wide soft ambient halo (Blur = 28, OffsetY = 4) fading smoothly across left/right/bottom ShellOuterGap;
    /// Layer 1 = focused downward key shadow (Blur = 16, OffsetY = 7).
    /// </summary>
    internal static (float Opacity, float Blur, float OffsetY)[] ShadowSpecs(bool dark) => dark
        ? [(0.17f, 26f, -10f), (0.76f, 14f, 8f)]
        : [(0.22f, 26f, 3f), (0.28f, 14f, 5f)];

    /// <summary>Ambient elevation behind the active tab spine so the unified front card (active spine + ContentSheet) floats cohesively.</summary>
    internal static (float Opacity, float Blur, float OffsetY)[] TabShadowSpecs(bool dark) => dark
        ? [(0.18f, 19f, 0f), (0.60f, 8f, 2f)]
        : [(0.23f, 16f, 2f), (0.17f, 7f, 1f)];

    /// <summary>Square top-left corner when joined to an active first tab; rounded ShellCornerRadius (10 DIP) on all free corners.</summary>
    internal static CornerRadius SheetCorners => new(0, WorkAreaRadius, WorkAreaRadius, WorkAreaRadius);

    internal bool IsFirstTabActiveAtStart()
    {
        if (ViewModel.SelectedTab is not { } tab) return false;
        if (_slot > 0 && _tabScroller is { } view)
            return Math.Abs(ViewModel.Tabs.IndexOf(tab) * _slot - view.HorizontalOffset) < 1;
        return IsFirstTab(tab) && (_tabScroller is null || _tabScroller.HorizontalOffset <= 0.5);
    }

    internal CornerRadius EffectiveSheetCorners() =>
        (_slot > 0 || IsFirstTabActiveAtStart())
            ? new CornerRadius(0, WorkAreaRadius, WorkAreaRadius, WorkAreaRadius)
            : new CornerRadius(WorkAreaRadius);

    private void SyncSheetCorners()
    {
        foreach (var (item, tail) in _tabTails)
            tail.Visual.IsVisible = item.IsSelected || ViewModel.SelectedTab?.HasCover != true;
        var want = EffectiveSheetCorners();
        if (PageHost.CornerRadius != want)
            PageHost.CornerRadius = want;
        ClipPageHost(new Windows.Foundation.Size(PageHost.ActualWidth, PageHost.ActualHeight));
        foreach (var pv in Descendants(PageHost).OfType<Views.PageView>())
            pv.SyncOuterCorners(want);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(
            PageTabs,
            FormattableString.Invariant($"sheetCorners={want.TopLeft},{want.TopRight},{want.BottomRight},{want.BottomLeft}"));
    }

    private void UpdateSheetShadow()
    {
        if (PageHost.XamlRoot is null || PageHost.ActualWidth < 1) return;
        try
        {
            var dark = IsResolvedDark;
            var corners = EffectiveSheetCorners();
            var sheet = PageHost.TransformToVisual(ShadowReceiver).TransformBounds(new Windows.Foundation.Rect(0, 0, PageHost.ActualWidth, PageHost.ActualHeight));
            var sheetInWorkArea = PageHost.TransformToVisual(WorkArea).TransformBounds(new Windows.Foundation.Rect(0, 0, PageHost.ActualWidth, PageHost.ActualHeight));
            var tab = Windows.Foundation.Rect.Empty;
            var tabInWorkArea = Windows.Foundation.Rect.Empty;
            if (PageTabs.SelectedItem is { } selected && PageTabs.ContainerFromItem(selected) is TabViewItem item && item.ActualWidth > 0)
            {
                var rawTab = item.TransformToVisual(ShadowReceiver).TransformBounds(new Windows.Foundation.Rect(0, 0, item.ActualWidth, item.ActualHeight + WorkAreaRadius));
                tabInWorkArea = item.TransformToVisual(WorkArea).TransformBounds(new Windows.Foundation.Rect(0, 0, item.ActualWidth, item.ActualHeight));

                // Clamp the active tab shadow caster strictly inside the visible _tabList/_tabScroller viewport
                // so a scrolled tab's shadow can never spill into the transparent TabStripFooter behind "+".
                UIElement? clipHost = (UIElement?)_tabScrollContent ?? (UIElement?)_tabScroller ?? _tabList;
                if (clipHost is FrameworkElement { ActualWidth: > 0 } fe)
                {
                    var clipRect = fe.TransformToVisual(ShadowReceiver).TransformBounds(new Windows.Foundation.Rect(0, 0, fe.ActualWidth, fe.ActualHeight + WorkAreaRadius));
                    var left = Math.Max(rawTab.Left, clipRect.Left);
                    var right = Math.Min(rawTab.Right, clipRect.Right);
                    var top = Math.Max(rawTab.Top, clipRect.Top);
                    var bottom = Math.Min(rawTab.Bottom, clipRect.Bottom);
                    tab = (right - left > 8.5 && bottom > top)
                        ? new Windows.Foundation.Rect(left, top, right - left, bottom - top)
                        : Windows.Foundation.Rect.Empty;
                }
                else
                {
                    tab = rawTab;
                }
            }
            PlaceTabPaper(tabInWorkArea, sheetInWorkArea);
            UpdateActiveTabFillets(tabInWorkArea, sheetInWorkArea);
            var covered = ViewModel.SelectedTab?.HasCover == true;
            var scroller = _activePageView?.PaperScroller;
            if (_shadowRoot != null) UpdateRearShadows(dark);
            if (_shadowRoot is not null && _lastCovered == covered && _paperScroller == scroller && sheet == _lastSheetRect && tab == _lastTabRect && dark == _lastShadowDark && corners == _lastShadowCorners) return;
            var rebind = _paperScroller != scroller || covered != _lastCovered || sheet != _lastSheetRect;
            _lastCovered = covered;
            _paperScroller = scroller;
            _lastSheetRect = sheet; _lastTabRect = tab; _lastShadowDark = dark; _lastShadowCorners = corners;

            if (_shadowRoot is null)
            {
                var c = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(ShadowReceiver).Compositor;
                _headerShadow = new Helpers.HeaderShadow(c);
                _shadowRoot = c.CreateContainerVisual();
                _shadowRoot.RelativeSizeAdjustment = Vector2.One;
                UpdateRearShadows(dark);
                for (var i = 0; i < 2; i++)
                {
                    Microsoft.UI.Composition.SpriteVisual Caster(out Microsoft.UI.Composition.DropShadow shadow)
                    {
                        var v = c.CreateSpriteVisual();
                        v.Brush = c.CreateColorBrush(Microsoft.UI.Colors.Transparent);
                        shadow = c.CreateDropShadow();
                        shadow.Color = Color.FromArgb(255, 0, 0, 0);
                        v.Shadow = shadow;
                        _shadowRoot.Children.InsertAtTop(v);
                        return v;
                    }
                    var sheetCaster = Caster(out var sheetShadow);
                    var tabCaster = Caster(out var tabShadow);
                    tabShadow.Mask = _headerShadow.Mask;
                    _shadowCasters.Add(new ShadowCaster(sheetCaster, tabCaster, sheetShadow, tabShadow));
                }
                Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetElementChildVisual(ShadowReceiver, _shadowRoot);
            }

            _headerShadow!.Update(sheet, tab, covered);
            var specs = ShadowSpecs(dark);
            var tabSpecs = TabShadowSpecs(dark);
            for (var i = 0; i < _shadowCasters.Count; i++)
            {
                var l = _shadowCasters[i];

                l.SheetShadow.Color = dark && i == 0 ? Color.FromArgb(255, 185, 157, 125) : Color.FromArgb(255, 0, 0, 0);
                l.SheetShadow.Opacity = specs[i].Opacity;
                l.SheetShadow.BlurRadius = specs[i].Blur;
                l.SheetShadow.Offset = new Vector3(0, specs[i].OffsetY, 0);
                l.TabShadow.Color = dark && i == 0 ? Color.FromArgb(255, 185, 157, 125) : Color.FromArgb(255, 0, 0, 0);
                l.TabShadow.Opacity = tabSpecs[i].Opacity;
                l.TabShadow.BlurRadius = tabSpecs[i].Blur;
                l.TabShadow.Offset = new Vector3(0, tabSpecs[i].OffsetY, 0);

                l.Tab.Offset = _headerShadow.Offset;
                l.Tab.Size = _headerShadow.Size;
                if (rebind) BindPaperShadow(l.Sheet, sheet, covered, scroller);
            }
        }
        catch (Exception ex) { Skalda.Core.Diagnostics.Log.Info($"Sheet shadow not available: {ex.Message}"); }
    }

    private static void BindPaperShadow(Microsoft.UI.Composition.SpriteVisual visual, Windows.Foundation.Rect sheet, bool covered, ScrollViewer? scroller)
    {
        visual.StopAnimation("Offset.Y");
        visual.StopAnimation("Size.Y");
        var top = (float)sheet.Top + ShadowTopInset + 52;
        var height = Math.Max(0, (float)sheet.Bottom - top - ShadowBottomInset);
        visual.Offset = new Vector3((float)sheet.Left + ShadowHorizontalInset, top, 0);
        visual.Size = new Vector2(Math.Max(0, (float)sheet.Width - 2 * ShadowHorizontalInset), height);
        if (!covered || scroller == null) return;
        var scroll = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetScrollViewerManipulationPropertySet(scroller);
        void Follow(string property, string formula, float value)
        {
            var expression = visual.Compositor.CreateExpressionAnimation(formula);
            expression.SetScalarParameter("rest", value);
            expression.SetReferenceParameter("scroll", scroll);
            visual.StartAnimation(property, expression);
        }
        Follow("Offset.Y", "rest + Clamp(220 + scroll.Translation.Y, 0, 220)", top);
        Follow("Size.Y", "Max(0, rest - Clamp(220 + scroll.Translation.Y, 0, 220))", height);
    }

    internal static void ClipTopRoundedElement(UIElement element, Windows.Foundation.Size size, double extraBottom = 0)
    {
        if (size.Width <= 0 || size.Height <= 0) return;
        try
        {
            var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(element);
            var r = new Vector2((float)WorkAreaRadius);
            visual.Clip = visual.Compositor.CreateRectangleClip(
                0, 0, (float)size.Width, (float)(size.Height + extraBottom),
                r, r, Vector2.Zero, Vector2.Zero);
        }
        catch (Exception) { }
    }

    // ------------------------------------------------------------------ tab colours

    private readonly Dictionary<TabViewItem, PageTabViewModel> _tabItems = [];
    private readonly Dictionary<TabViewItem, PropertyChangedEventHandler> _tabHandlers = [];
    private readonly Dictionary<TabViewItem, (Microsoft.UI.Composition.SpriteVisual Visual, Microsoft.UI.Composition.CompositionColorGradientStop TopStop, Microsoft.UI.Composition.CompositionColorGradientStop BottomStop)> _tabTails = [];
    private readonly Dictionary<TabViewItem, Color> _tabTailCoverOverride = [];
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<TabViewItem, object> _hookedTabContainers = new();
    private static readonly SolidColorBrush ClearBrush = new(Microsoft.UI.Colors.Transparent);

    private readonly Dictionary<TabViewItem, List<Action>> _tabCallbacks = [];

    private void UnhookTabContainer(TabViewItem item)
    {
        if (_tabCallbacks.Remove(item, out var callbacks))
            foreach (var detach in callbacks) detach();
        if (_tabItems.Remove(item, out var oldTab) && _tabHandlers.Remove(item, out var handler))
            oldTab.PropertyChanged -= handler;
        _tabTailCoverOverride.Remove(item);
        _tabTails.Remove(item);
        _hoveredTabs.Remove(item);
        RemoveTabCover(item);
    }

    private void TabsGeometryChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args) =>
        QueueTabGeometry();

    private void CleanupSurfaceCaches()
    {
        ViewModel.Tabs.CollectionChanged -= TabsGeometryChanged;
        foreach (var callbacks in _tabCallbacks.Values)
            foreach (var detach in callbacks) detach();
        _tabCallbacks.Clear();
        foreach (var (item, tab) in _tabItems)
        {
            if (_tabHandlers.TryGetValue(item, out var handler))
                tab.PropertyChanged -= handler;
        }
        _tabItems.Clear();
        _tabHandlers.Clear();
        _tabTails.Clear();
        _tabTailCoverOverride.Clear();
        _hoveredTabs.Clear();
        _coverPages.Clear();
    }

    /// <summary>
    /// Hooks a tab container synchronously, enforcing transparent outer wrappers and a rounded hardware-clipped
    /// <c>TabContainer</c> spine driven purely by per-item <c>ThemeDictionaries</c> (zero local Background overrides).
    /// </summary>
    private void HookTabColour(TabViewItem item)
    {
        if (_windowClosed) return;
        item.ApplyTemplate();
        if (!_hookedTabContainers.TryGetValue(item, out _))
        {
            _hookedTabContainers.Add(item, new object());
            item.UseLayoutRounding = true;
            item.UseSystemFocusVisuals = false;
            item.Background = ClearBrush;
            item.BorderThickness = new Thickness(0);
            item.Margin = new Thickness(0);
            item.CornerRadius = new CornerRadius(WorkAreaRadius, WorkAreaRadius, 0, 0);
            if (Descendants(item).OfType<Grid>().FirstOrDefault(g => g.Name == "LayoutRoot") is { } layoutRoot)
            {
                layoutRoot.UseLayoutRounding = true;
                layoutRoot.Background = ClearBrush;
            }
            HookTabCover(item);
            HookTabCloseButtonReveal(item);
            item.DataContextChanged += (_, _) => HookTabColour(item);
            item.Unloaded += (_, _) => UnhookTabContainer(item);
            if (TabTailHostOf(item) is { } tailHost)
            {
                tailHost.UseLayoutRounding = true;
                EnsureTabTailVisual(item, tailHost);
                tailHost.SizeChanged += (_, e) => ResizeTabTailVisual(item, e.NewSize);
            }
            if (TabSpineOf(item) is { } spine)
            {
                spine.UseLayoutRounding = true;
                spine.CornerRadius = new CornerRadius(WorkAreaRadius, WorkAreaRadius, 0, 0);
                spine.SizeChanged += (_, e) => ClipTopRoundedElement(spine, e.NewSize, extraBottom: 0);
                ClipTopRoundedElement(spine, new Windows.Foundation.Size(spine.ActualWidth, spine.ActualHeight), extraBottom: 0);
            }
            if (TabContainerOf(item) is { } container)
            {
                container.UseLayoutRounding = true;
                container.CornerRadius = new CornerRadius(WorkAreaRadius, WorkAreaRadius, 0, 0);
            }
        }
        else if (!_tabTails.ContainsKey(item) && TabTailHostOf(item) is { } recycledTailHost)
        {
            // Container was recycled or re-attached after Unloaded (e.g. drag-reorder): recreate the tail visual cleanly.
            EnsureTabTailVisual(item, recycledTailHost);
        }

        if (item.DataContext is not PageTabViewModel tab)
        {
            UnhookTabContainer(item);
            return;
        }

        if (!_tabCallbacks.ContainsKey(item))
        {
            var callbacks = _tabCallbacks[item] = [];
            void Watch(DependencyObject source, DependencyProperty property, DependencyPropertyChangedCallback changed)
            {
                var token = source.RegisterPropertyChangedCallback(property, changed);
                callbacks.Add(() => source.UnregisterPropertyChangedCallback(property, token));
            }
            if (TabSpineOf(item) is { } spine)
            {
                Watch(spine, FrameworkElement.MarginProperty, (_, _) => EnforceFirstTabContainerFlush(item, spine));
                Watch(spine, Panel.BackgroundProperty, (_, _) => SyncTabTailBrush(item));
            }
            if (TabContainerOf(item) is { } container)
            {
                Watch(container, FrameworkElement.MarginProperty, (_, _) => EnforceFirstTabContainerFlush(item, container));
                Watch(item, Microsoft.UI.Xaml.Controls.Primitives.SelectorItem.IsSelectedProperty, (_, _) =>
                {
                    EnforceFirstTabContainerFlush(item, container);
                    if (TabSpineOf(item) is { } sp) EnforceFirstTabContainerFlush(item, sp);
                    SyncSheetCorners();
                    UpdateInactiveTabsDepthOcclusion();
                    SyncTabTailBrush(item);
                    UpdateTabCloseButtonReveal(item);
                });
            }
        }

        if (_tabItems.TryGetValue(item, out var prevTab))
        {
            if (ReferenceEquals(prevTab, tab)) return;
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
            else if (e.PropertyName is nameof(PageTabViewModel.Cover) or nameof(PageTabViewModel.CoverImagePath) or nameof(PageTabViewModel.CoverOffset))
            {
                ApplyTabCover(item, tab);
                ApplyTabColour(item, tab);
                ApplySheetColour();
                QueueSheetShadow();
            }
        };
        _tabHandlers[item] = onChange;
        tab.PropertyChanged += onChange;

        ApplyTabColour(item, tab);
        QueueTabGeometry();
        UpdateTabAdaptiveBounds();
        // Only animate newly created tabs after startup has settled (never on initial window open!)
        if (_startupTabsSettled && isFreshBind && TabContainerOf(item) is { } label)
            Helpers.Motion.ContentSwitch(label);
    }

    private static Grid? TabContainerOf(TabViewItem item) => Descendants(item).OfType<Grid>().FirstOrDefault(g => g.Name == "TabContainer");
    private static Grid? TabSpineOf(TabViewItem item) => Descendants(item).OfType<Grid>().FirstOrDefault(g => g.Name == "TabSpine");
    private static Border? TabTailHostOf(TabViewItem item) => Descendants(item).OfType<Border>().FirstOrDefault(b => b.Name == "TabTailHost");

    /// <summary>
    /// Creates a pure Composition <see cref="Microsoft.UI.Composition.SpriteVisual"/> extending +16 DIP below the 52 DIP tab spine
    /// (Y = 50..68 inside the tab, i.e. Y = 58..76 in WorkArea behind opaque PageHost) without adding any XAML/UIA bounding-box height.
    /// </summary>
    private static byte InactiveContactBottomAlpha(bool dark) => dark ? (byte)0x54 : (byte)0x2C;

    private static Color BlendShadowOver(Color src, byte blackAlpha)
    {
        if (src.A == 0 || blackAlpha == 0) return src;
        var k = 1.0 - blackAlpha / 255.0;
        return Color.FromArgb(
            src.A,
            (byte)Math.Clamp(Math.Round(src.R * k), 0, 255),
            (byte)Math.Clamp(Math.Round(src.G * k), 0, 255),
            (byte)Math.Clamp(Math.Round(src.B * k), 0, 255));
    }

    private void EnsureTabTailVisual(TabViewItem item, Border tailHost)
    {
        try
        {
            if (_tabTails.ContainsKey(item)) return;
            var hostVisual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(tailHost);
            var c = hostVisual.Compositor;
            var brush = c.CreateLinearGradientBrush();
            brush.StartPoint = new Vector2(0f, 0f);
            brush.EndPoint = new Vector2(0f, 1f);
            var topStop = c.CreateColorGradientStop(0.0f, Microsoft.UI.Colors.Transparent);
            var bottomStop = c.CreateColorGradientStop(0.65f, Microsoft.UI.Colors.Transparent);
            brush.ColorStops.Add(topStop);
            brush.ColorStops.Add(bottomStop);
            var sprite = c.CreateSpriteVisual();
            sprite.Brush = brush;
            sprite.Offset = new Vector3(0, 52f, 0);
            sprite.Size = new Vector2((float)Math.Max(0, tailHost.ActualWidth), (float)TabTailHeight);
            Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetElementChildVisual(tailHost, sprite);
            _tabTails[item] = (sprite, topStop, bottomStop);
            SyncTabTailBrush(item);
        }
        catch (Exception) { }
    }

    private void ResizeTabTailVisual(TabViewItem item, Windows.Foundation.Size size)
    {
        if (!_tabTails.TryGetValue(item, out var tail)) return;
        tail.Visual.Offset = new Vector3(0, (float)size.Height, 0);
        tail.Visual.Size = new Vector2((float)Math.Max(0, size.Width), (float)TabTailHeight);
    }

    private void SyncTabTailBrush(TabViewItem item)
    {
        if (!_tabTails.TryGetValue(item, out var tail)) return;
        // A cover owns the rounded seam. Keep the exposed paper corner filled on plain pages.
        tail.Visual.IsVisible = item.IsSelected || ViewModel.SelectedTab?.HasCover != true;
        Color baseColor;
        if (_tabTailCoverOverride.TryGetValue(item, out var coverColor))
            baseColor = coverColor;
        else if (TabSpineOf(item)?.Background is SolidColorBrush scb)
            baseColor = scb.Color;
        else
            baseColor = Microsoft.UI.Colors.Transparent;

        if (item.IsSelected || baseColor.A == 0)
        {
            tail.TopStop.Color = baseColor;
            tail.BottomStop.Color = baseColor;
        }
        else
        {
            var dark = IsResolvedDark;
            var alpha = InactiveContactBottomAlpha(dark);
            tail.TopStop.Color = BlendShadowOver(baseColor, alpha);
            tail.BottomStop.Color = BlendShadowOver(baseColor, (byte)Math.Round(alpha * 0.45));
        }
    }

    internal void SetTabTailCoverColor(TabViewItem item, Color? color)
    {
        if (color is { } c) _tabTailCoverOverride[item] = c;
        else _tabTailCoverOverride.Remove(item);
        SyncTabTailBrush(item);
    }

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
    /// Enforces deterministic tab coloring purely through per-item ThemeDictionaries:
    /// previously-selected and never-selected inactive tabs resolve the exact same brush (0 RGB drift),
    /// active tabs fuse seamlessly with <see cref="PageSurface.Active"/> (or <c>SkaldaTabCover</c> when covered),
    /// and outer wrappers stay 100% transparent so no sharp corner rectangle can ever appear.
    /// </summary>
    private void ApplyTabColour(TabViewItem item, PageTabViewModel tab)
    {
        var palette = tab.Palette;
        var covered = tab.HasCover;
        var opaque = ViewModel.Appearance.DisableTransparency || _effectiveSolidSurface;
        var dark = IsResolvedDark;
        foreach (var state in TabStates)
        {
            var key = "TabViewItemHeaderBackground" + state;
            item.Resources.Remove(key);
            foreach (var rd in item.Resources.ThemeDictionaries.Values.OfType<ResourceDictionary>())
                rd.Remove(key);
        }
        item.Resources.Remove("TabViewSelectedItemHeaderMargin");

        Brush inactive, hover;
        if (covered)
        {
            inactive = ClearBrush;
            hover = ClearBrush;
        }
        else if (palette is not null)
        {
            var tint = ChromeSeparation.Separate(palette.InactiveTab, palette.Background, dark);
            var hoverRgb = ChromeSeparation.Separate(palette.InactiveTabHover, palette.Background, dark);
            var alpha = opaque ? (byte)255 : (byte)238;
            inactive = new SolidColorBrush(Color.FromArgb(alpha, tint.R, tint.G, tint.B));
            hover = new SolidColorBrush(Color.FromArgb(opaque ? (byte)255 : (byte)248, hoverRgb.R, hoverRgb.G, hoverRgb.B));
        }
        else if (opaque)
        {
            var ladder = ConceptATokens.ForTheme(dark);
            inactive = new SolidColorBrush(ToColor(ladder.InactiveTabSpine));
            hover = new SolidColorBrush(ToColor(ladder.InactiveTabHover));
        }
        else
        {
            // Concept A warm stationery inactive tab spine (#1D1815 Dark / #F1EBE1 Light) & isolated single-tab hover (#241E1A / #F6F1E9)
            var ladder = ConceptATokens.ForTheme(dark);
            inactive = new SolidColorBrush(Color.FromArgb(242, ladder.InactiveTabSpine.R, ladder.InactiveTabSpine.G, ladder.InactiveTabSpine.B));
            hover = new SolidColorBrush(Color.FromArgb(250, ladder.InactiveTabHover.R, ladder.InactiveTabHover.G, ladder.InactiveTabHover.B));
        }

        SetTabThemeResource(item, "TabViewItemHeaderBackground", Helpers.ThemeResolver.CloneBrush(inactive));
        SetTabThemeResource(item, "TabViewItemHeaderBackgroundPointerOver", Helpers.ThemeResolver.CloneBrush(hover));
        SetTabThemeResource(item, "TabViewItemHeaderBackgroundPressed", Helpers.ThemeResolver.CloneBrush(hover));
        SetTabThemeResource(item, "TabViewItemHeaderBackgroundSelected", covered ? ClearBrush : PageSurface.Active);

        Brush inactiveFg, selectedFg;
        if (palette is not null)
        {
            var inactiveRgb = ChromeSeparation.Separate(palette.InactiveTab, palette.Background, dark);
            inactiveFg = Helpers.ThemeResolver.ToBrush(Wcag.BestTextColor(inactiveRgb));
            selectedFg = Helpers.ThemeResolver.ToBrush(Wcag.BestTextColor(palette.Background));
        }
        else
        {
            inactiveFg = Helpers.ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);
            selectedFg = Helpers.ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
        }
        SetTabThemeResource(item, "TabViewItemHeaderForeground", Helpers.ThemeResolver.CloneBrush(inactiveFg));
        SetTabThemeResource(item, "TabViewItemIconForeground", Helpers.ThemeResolver.CloneBrush(inactiveFg));
        SetTabThemeResource(item, "TabViewItemHeaderCloseButtonForeground", Helpers.ThemeResolver.CloneBrush(inactiveFg));
        SetTabThemeResource(item, "TabViewItemHeaderForegroundSelected", Helpers.ThemeResolver.CloneBrush(selectedFg));
        SetTabThemeResource(item, "TabViewItemIconForegroundSelected", Helpers.ThemeResolver.CloneBrush(selectedFg));
        SetTabThemeResource(item, "TabViewItemHeaderSelectedCloseButtonForeground", Helpers.ThemeResolver.CloneBrush(selectedFg));
        SetTabThemeResource(item, "TabViewItemHeaderForegroundPointerOver", Helpers.ThemeResolver.CloneBrush(selectedFg));
        SetTabThemeResource(item, "TabViewItemIconForegroundPointerOver", Helpers.ThemeResolver.CloneBrush(selectedFg));
        SetTabThemeResource(item, "TabViewItemHeaderPointerOverCloseButtonForeground", Helpers.ThemeResolver.CloneBrush(selectedFg));
        SetTabThemeResource(item, "TabViewItemHeaderForegroundPressed", Helpers.ThemeResolver.CloneBrush(selectedFg));
        SetTabThemeResource(item, "TabViewItemHeaderPressedCloseButtonForeground", Helpers.ThemeResolver.CloneBrush(selectedFg));

        // 0 margin in every state keeps Tab 0 at X = 0; TabSpine's +16 DIP downward tail fuses behind PageHost with 0 px seam at any DPI.
        SetTabThemeValue(item, "TabViewSelectedItemHeaderMargin", new Thickness(0));
        item.Background = ClearBrush;
        var targetTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
        item.RequestedTheme = dark ? ElementTheme.Light : ElementTheme.Dark;
        item.RequestedTheme = targetTheme;
        if (!covered)
        {
            var fg = ReferenceEquals(tab, ViewModel.SelectedTab) ? selectedFg : inactiveFg;
            SetTabTextForeground(item, fg);
        }
        if (TabSpineOf(item) is { } spine)
        {
            EnforceFirstTabContainerFlush(item, spine);
            ClipTopRoundedElement(spine, new Windows.Foundation.Size(spine.ActualWidth, spine.ActualHeight), extraBottom: 0);
        }
        if (TabContainerOf(item) is { } container)
            EnforceFirstTabContainerFlush(item, container);
        SyncTabTailBrush(item);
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

    private Color ResolveTopSheetBackingColor(bool dark) =>
        ViewModel.SelectedTab is { HasCover: true } covered
            ? Views.PageView.ComputeCoverBackingColor(covered, dark)
            : PageSurface.Active.Color;

    private void ApplySheetColour()
    {
        var dark = IsResolvedDark;
        PageSurface.SetTheme(dark);
        PageSurface.SetActive(ViewModel.SelectedTab?.Palette, dark);
        EmptyPageSurface.Background = PageSurface.Active;
        foreach (var (item, tab) in _tabItems)
        {
            if (!tab.HasCover)
            {
                var isSelected = ReferenceEquals(tab, ViewModel.SelectedTab);
                var fgKey = isSelected ? "TabViewItemHeaderForegroundSelected" : "TabViewItemHeaderForeground";
                if (item.Resources.TryGetValue(fgKey, out var bObj) && bObj is Brush fgBrush)
                    SetTabTextForeground(item, fgBrush);
            }
        }
        RefreshTabCovers();
        UpdateInactiveTabsDepthOcclusion();
        SyncSheetCorners();
        QueueSheetShadow();
        QueueTabGeometry();
        PageHost.BorderThickness = new Thickness(0);
        PageHost.BorderBrush = ClearBrush;
        // Critical structural fix for ALL 4 rounded corners of ContentSheet:
        // Never paint PageHost's full-height background with the cover's dark/brown top color (which reached down behind the bottom 10 DIP corners!).
        // PageHost itself stays Transparent while PageView's top-aligned CoverArea (Height=296, top-rounded) paints the top cover zone
        // and bottom-rounded PageBodySurfaceBacking + SheetSurface paint the lower page body cleanly inside the 10 DIP Composition clip!
        PageHost.Background = ClearBrush;
        foreach (var item in _tabItems.Keys)
        {
            SyncTabTailBrush(item);
            UpdateTabCloseButtonReveal(item);
        }
    }

    // ------------------------------------------------------------------ Tier-2 card stack depth & tab close button hover reveal

    private readonly HashSet<TabViewItem> _hoveredTabs = [];

    private void HookTabCloseButtonReveal(TabViewItem item)
    {
        item.PointerEntered += (_, _) => { _hoveredTabs.Add(item); UpdateTabCloseButtonReveal(item); UpdateInactiveTabsDepthOcclusion(); };
        item.PointerExited += (_, _) => { _hoveredTabs.Remove(item); UpdateTabCloseButtonReveal(item); UpdateInactiveTabsDepthOcclusion(); };
        item.PointerCanceled += (_, _) => { _hoveredTabs.Remove(item); UpdateTabCloseButtonReveal(item); UpdateInactiveTabsDepthOcclusion(); };
        item.Unloaded += (_, _) => { if (_hoveredTabs.Remove(item)) UpdateInactiveTabsDepthOcclusion(); };
        UpdateTabCloseButtonReveal(item);
    }

    private void UpdateTabCloseButtonReveal(TabViewItem item)
    {
        if (Descendants(item).OfType<Button>().FirstOrDefault(b => b.Name == "CloseButton") is not { } closeBtn) return;
        var show = item.IsSelected || _hoveredTabs.Contains(item);
        // Zero composition Translation offset & non-hit-testable when hidden (DESIGN_SYSTEM.md §4, BUG-01, BUG-19)
        Helpers.Motion.HoverReveal(closeBtn, show, Vector2.Zero, keepHitTestableWhenHidden: false);
    }

    /// <summary>
    /// Tier-2 elevation: casts a warm directional contact shadow from ContentSheet's top edge and the active tab spine's
    /// side edges onto background inactive tab spines, plus a subtle left overlap shadow separating adjacent colorless
    /// inactive spines without flat 1px dividers (strictly clipped inside inactive TabSpine; hidden on active tab).
    /// </summary>
    private void UpdateInactiveTabsDepthOcclusion()
    {
        var dark = IsResolvedDark;
        var selectedIdx = ViewModel.SelectedTab is { } sel ? ViewModel.Tabs.IndexOf(sel) : -1;
        var bottomAlpha = InactiveContactBottomAlpha(dark);
        var sideAlpha = dark ? (byte)0x50 : (byte)0x29;
        var shadowTint = dark ? Color.FromArgb(255, 0, 0, 0) : Color.FromArgb(255, 0x36, 0x28, 0x18);

        foreach (var (item, tab) in _tabItems)
        {
            if (Descendants(item).OfType<Grid>().FirstOrDefault(g => g.Name == "InactiveTabOcclusionLayer") is not { } layer)
                continue;

            var idx = ViewModel.Tabs.IndexOf(tab);
            var isSelected = idx >= 0 && idx == selectedIdx;
            if (Descendants(item).OfType<Border>().FirstOrDefault(b => b.Name == "SpineRim") is { } rim)
                rim.BorderBrush = dark ? new SolidColorBrush(Color.FromArgb((byte)(isSelected ? 43 : 24), 255, 236, 212)) : null;
            if (isSelected)
            {
                layer.Visibility = Visibility.Collapsed;
                continue;
            }

            layer.Visibility = Visibility.Visible;
            if (Descendants(layer).OfType<Border>().FirstOrDefault(b => b.Name == "InactiveBottomContactShadow") is { } bottom)
            {
                var bg = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(0, 1) };
                bg.GradientStops.Add(new GradientStop { Offset = 0.0, Color = Color.FromArgb(0, shadowTint.R, shadowTint.G, shadowTint.B) });
                bg.GradientStops.Add(new GradientStop { Offset = 0.55, Color = Color.FromArgb((byte)(bottomAlpha / 3), shadowTint.R, shadowTint.G, shadowTint.B) });
                bg.GradientStops.Add(new GradientStop { Offset = 1.0, Color = Color.FromArgb(bottomAlpha, shadowTint.R, shadowTint.G, shadowTint.B) });
                bottom.Background = bg;
            }
            if (Descendants(layer).OfType<Border>().FirstOrDefault(b => b.Name == "InactiveRightEdgeShadow") is { } rightEdge)
            {
                var isLeftNeighborOfActive = selectedIdx > 0 && idx == selectedIdx - 1;
                rightEdge.Visibility = isLeftNeighborOfActive ? Visibility.Visible : Visibility.Collapsed;
                if (isLeftNeighborOfActive)
                {
                    var rg = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 0) };
                    rg.GradientStops.Add(new GradientStop { Offset = 0.0, Color = Color.FromArgb(0, shadowTint.R, shadowTint.G, shadowTint.B) });
                    rg.GradientStops.Add(new GradientStop { Offset = 1.0, Color = Color.FromArgb(sideAlpha, shadowTint.R, shadowTint.G, shadowTint.B) });
                    rightEdge.Background = rg;
                }
            }
            if (Descendants(layer).OfType<Border>().FirstOrDefault(b => b.Name == "InactiveLeftEdgeShadow") is { } leftEdge)
            {
                var isRightNeighborOfActive = selectedIdx >= 0 && idx == selectedIdx + 1;
                var isInactiveOverlap = !isRightNeighborOfActive && idx > 0 && !_hoveredTabs.Contains(item);
                leftEdge.Visibility = (isRightNeighborOfActive || isInactiveOverlap) ? Visibility.Visible : Visibility.Collapsed;
                if (isRightNeighborOfActive)
                {
                    var lg = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 0) };
                    lg.GradientStops.Add(new GradientStop { Offset = 0.0, Color = Color.FromArgb(sideAlpha, shadowTint.R, shadowTint.G, shadowTint.B) });
                    lg.GradientStops.Add(new GradientStop { Offset = 1.0, Color = Color.FromArgb(0, shadowTint.R, shadowTint.G, shadowTint.B) });
                    leftEdge.Background = lg;
                }
                else if (isInactiveOverlap)
                {
                    var overlapAlpha = dark ? (byte)0x2E : (byte)0x17;
                    var lg = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 0) };
                    lg.GradientStops.Add(new GradientStop { Offset = 0.0, Color = Color.FromArgb(overlapAlpha, shadowTint.R, shadowTint.G, shadowTint.B) });
                    lg.GradientStops.Add(new GradientStop { Offset = 0.35, Color = Color.FromArgb((byte)(overlapAlpha / 3), shadowTint.R, shadowTint.G, shadowTint.B) });
                    lg.GradientStops.Add(new GradientStop { Offset = 0.80, Color = Color.FromArgb(0, shadowTint.R, shadowTint.G, shadowTint.B) });
                    leftEdge.Background = lg;
                }
            }
        }
    }

    private void RefreshAllTabColours()
    {
        foreach (var (item, tab) in _tabItems.ToList()) ApplyTabColour(item, tab);
        ApplySheetColour();
    }

    // ------------------------------------------------------------------ the first tab sits flush with the sheet

    private bool _geometryQueued, _startupTabsSettled;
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

    /// <summary>
    /// Keeps the tab strip aligned with the inset page header (zero negative margins)
    /// and syncs dynamic top-left sheet rounding.
    /// </summary>
    private void UpdateTabGeometry()
    {
        if (PageHost.XamlRoot is null) return;
        _tabList ??= Descendants(PageTabs).OfType<ListView>().FirstOrDefault(l => l.Name == "TabListView");
        var first = ViewModel.Tabs.FirstOrDefault();
        if (!ReferenceEquals(first, _firstTab))
        {
            var old = _firstTab;
            _firstTab = first;
            foreach (var (item, tab) in _tabItems.ToList())
                if (ReferenceEquals(tab, old) || ReferenceEquals(tab, first)) ApplyTabColour(item, tab);
        }
        var firstItem = first is null ? null : PageTabs.ContainerFromItem(first) as TabViewItem;
        SetUpTabScroll();
        FlushTabStripStart();
        if (firstItem is not null)
        {
            if (TabSpineOf(firstItem) is { } firstSpine) EnforceFirstTabContainerFlush(firstItem, firstSpine);
            if (TabContainerOf(firstItem) is { } firstContainer) EnforceFirstTabContainerFlush(firstItem, firstContainer);
        }
        ClipPageTabsToWorkArea(new Windows.Foundation.Size(WorkArea.ActualWidth, WorkArea.ActualHeight));
        UpdateInactiveTabsDepthOcclusion();
        SyncSheetCorners();
        PlaceTabCovers();
        QueueSheetShadow();
    }

    /// <summary>
    /// Structurally zeroes WinUI's internal leading template spacers on TabContainerGrid, TabScrollViewer,
    /// ScrollContentPresenter, and TabsItemsPresenter so TabListView, TabViewItem[0], PageTopBar, and CoverArea
    /// all share the same left edge with zero negative margins.
    /// </summary>
    private void FlushTabStripStart()
    {
        if (_tabList is null || RootGrid.FlowDirection != FlowDirection.LeftToRight) return;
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
        foreach (var lb in Descendants(PageTabs).OfType<Border>().Where(b => b.Name == "LeftBottomBorderLine"))
        {
            lb.Width = 0;
            lb.Visibility = Visibility.Collapsed;
        }
        if (Descendants(PageTabs).OfType<ContentPresenter>().FirstOrDefault(p => p.Name == "LeftContentPresenter") is { } leftPresenter)
        {
            leftPresenter.Width = 0;
            leftPresenter.Margin = new Thickness(0);
            leftPresenter.Padding = new Thickness(0);
            leftPresenter.Visibility = Visibility.Collapsed;
        }
        var topPad = Skalda.Core.Theming.CoverGeometry.ShellOuterGap;
        var wantPad = new Thickness(0, topPad, 0, TabTailHeight);
        if (_tabList is not null)
        {
            if (_tabList.ItemContainerTransitions is not { Count: 0 })
                _tabList.ItemContainerTransitions = new Microsoft.UI.Xaml.Media.Animation.TransitionCollection();
            _tabList.BorderThickness = new Thickness(0);
            if (_tabList.Padding != wantPad) _tabList.Padding = wantPad;
            _tabScroller ??= Descendants(_tabList).OfType<ScrollViewer>().FirstOrDefault();
        }
        if (_tabScroller is not null)
        {
            _tabScroller.ApplyTemplate();
            _tabScroller.BorderThickness = new Thickness(0);
            _tabScroller.Padding = new Thickness(0);
            _tabScroller.Margin = new Thickness(0);
            _tabScrollContent ??= Descendants(_tabScroller).OfType<ScrollContentPresenter>().FirstOrDefault();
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
            }
        }
    }

    /// <summary>For the UI tests: the sheet's corners and the first tab's offset from the sheet's left edge (DIP).</summary>
    internal (CornerRadius Corners, double FirstTabOffset)? SheetGeometry()
    {
        if (PageHost.XamlRoot is null || ViewModel.Tabs.FirstOrDefault() is not { } first || PageTabs.ContainerFromItem(first) is not TabViewItem item) return null;
        return (PageHost.CornerRadius, item.TransformToVisual(PageHost).TransformPoint(new Windows.Foundation.Point(0, 0)).X);
    }

    // ------------------------------------------------------------------ active tab concave fillets (reverse scoops)

    private const double ActiveTabFilletRadius = 9.0;

    /// <summary>
    /// Positions and colors the vector concave fillets at the base of the active tab spine where it fuses into
    /// <c>ContentSheet</c> / <c>CoverArea</c>. For Tab 0 at scroll start, the left fillet stays hidden so the left wall
    /// remains pixel-flush (<c>ΔX = 0 px</c>) while the right fillet curves cleanly into the sheet top edge.
    /// </summary>
    private void UpdateActiveTabFillets(Windows.Foundation.Rect tabInWorkArea, Windows.Foundation.Rect sheetInWorkArea)
    {
        if (ActiveTabFilletsHost is null) return;
        ActiveTabLeftTint.Visibility = ActiveTabRightTint.Visibility = Visibility.Collapsed;
        if (ViewModel.SelectedTab is not { } selected || tabInWorkArea.IsEmpty || tabInWorkArea.Width < 4 || sheetInWorkArea.Width < 4)
        {
            ActiveTabLeftFillet.Visibility = Visibility.Collapsed;
            ActiveTabRightFillet.Visibility = Visibility.Collapsed;
            return;
        }

        // Clip strictly to the visible tab strip width so a scrolled tab's fillet never leaks over the '+' button or right plate
        var stripLeft = PageTabs.Margin.Left;
        var stripMaxRight = WorkArea.ActualWidth - PageTabs.Margin.Right;
        UIElement? clipHost = (UIElement?)_tabScrollContent ?? (UIElement?)_tabScroller ?? _tabList;
        if (clipHost is FrameworkElement { ActualWidth: > 0 } fe)
        {
            try
            {
                var r = fe.TransformToVisual(WorkArea).TransformBounds(new Windows.Foundation.Rect(0, 0, fe.ActualWidth, fe.ActualHeight));
                stripLeft = Math.Max(stripLeft, r.Left);
                stripMaxRight = Math.Min(stripMaxRight, r.Right + ActiveTabFilletRadius + 1);
            }
            catch (ArgumentException) { }
        }
        ActiveTabFilletsHost.Clip = new RectangleGeometry
        {
            Rect = new Windows.Foundation.Rect(stripLeft, 0, Math.Max(0, stripMaxRight - stripLeft), 62)
        };

        var filletTop = sheetInWorkArea.Top - ActiveTabFilletRadius;
        var showLeft = !IsFirstTabActiveAtStart() && tabInWorkArea.Left >= stripLeft + ActiveTabFilletRadius;
        var showRight = tabInWorkArea.Right <= WorkArea.ActualWidth - WorkAreaRadius && tabInWorkArea.Right <= stripMaxRight - ActiveTabFilletRadius + 0.5;

        Brush MakeFilletBrush(double filletX, double filletY)
        {
            if (selected.HasCover)
            {
                var imagePath = IsReadableNonEmptyFile(selected.CoverImagePath) && !_failedCoverPaths.Contains(selected.CoverImagePath!)
                    ? selected.CoverImagePath
                    : null;
                var kind = Helpers.CoverPaint.KindOf(selected.Cover, imagePath);
                if (kind == Helpers.CoverPaint.Kind.Color)
                    return Helpers.Bind.CoverBrush(selected.Cover);
                if (kind == Helpers.CoverPaint.Kind.Picture)
                {
                    var src = _activePageView?.CoverSource ?? Helpers.CoverPaint.PictureSource(selected.Cover, imagePath, decodeWidth: 1280);
                    var px = Helpers.CoverPaint.PixelSize(src);
                    if (src is not null && px.W > 0 && px.H > 0)
                    {
                        var pageW = Math.Max(1, PageHost.ActualWidth - 20);
                        var pageH = Views.PageView.CoverHeight;
                        var offset = selected.HasImageCover ? selected.CoverOffset : 0;
                        // Fillet coordinates relative to PageRoot origin (0, sheetInWorkArea.Top)
                        var originX = filletX - sheetInWorkArea.Left - 10;
                        var originY = filletY - sheetInWorkArea.Top;
                        var imgBrush = new ImageBrush { ImageSource = src, Stretch = Stretch.Fill };
                        Helpers.CoverPaint.PlacePicture(
                            imgBrush,
                            Helpers.CoverPaint.PictureRect(pageW, pageH, px, offset, (originX, originY)),
                            ActiveTabFilletRadius + 1,
                            ActiveTabFilletRadius + 1);
                        return imgBrush;
                    }
                    // Still decoding photo cover: match cover backing tone cleanly
                    return new SolidColorBrush(ResolveTopSheetBackingColor(IsResolvedDark));
                }
            }
            return PageSurface.Active;
        }

        if (showLeft)
        {
            var leftX = tabInWorkArea.Left - ActiveTabFilletRadius;
            Canvas.SetLeft(ActiveTabLeftFillet, leftX);
            Canvas.SetTop(ActiveTabLeftFillet, filletTop);
            ActiveTabLeftFillet.Fill = MakeFilletBrush(leftX, filletTop);
            ActiveTabLeftFillet.Visibility = Visibility.Visible;
            if (selected.HasCover && Helpers.CoverPaint.Night(selected.Cover, IsResolvedDark) is { } tint)
            {
                Canvas.SetLeft(ActiveTabLeftTint, Canvas.GetLeft(ActiveTabLeftFillet));
                Canvas.SetTop(ActiveTabLeftTint, filletTop);
                ActiveTabLeftTint.Fill = tint;
                ActiveTabLeftTint.Visibility = Visibility.Visible;
            }
        }
        else
        {
            ActiveTabLeftFillet.Visibility = Visibility.Collapsed;
        }

        if (showRight)
        {
            var rightX = tabInWorkArea.Right - 1.0;
            Canvas.SetLeft(ActiveTabRightFillet, rightX);
            Canvas.SetTop(ActiveTabRightFillet, filletTop);
            ActiveTabRightFillet.Fill = MakeFilletBrush(rightX, filletTop);
            ActiveTabRightFillet.Visibility = Visibility.Visible;
            if (selected.HasCover && Helpers.CoverPaint.Night(selected.Cover, IsResolvedDark) is { } tint)
            {
                Canvas.SetLeft(ActiveTabRightTint, Canvas.GetLeft(ActiveTabRightFillet));
                Canvas.SetTop(ActiveTabRightTint, filletTop);
                ActiveTabRightTint.Fill = tint;
                ActiveTabRightTint.Visibility = Visibility.Visible;
            }
        }
        else
        {
            ActiveTabRightFillet.Visibility = Visibility.Collapsed;
        }
    }

    // ------------------------------------------------------------------ paper over the active tab

    private void PlaceTabPaper(Windows.Foundation.Rect tab, Windows.Foundation.Rect sheet)
    {
        var on = ViewModel.Settings.PaperTexture && !tab.IsEmpty && tab.Width > 0 && sheet.Y > tab.Y && ViewModel.SelectedTab is not { HasCover: true };
        TabPaper.IsOn = on;
        if (!on) return;
        var clampedX = Math.Max(sheet.X, tab.X);
        var clampedW = Math.Max(0, tab.Right - clampedX);
        var h = sheet.Y - tab.Y;
        TabPaper.Margin = new Thickness(clampedX, tab.Y, 0, 0);
        TabPaper.Width = clampedW;
        TabPaper.Height = h;
        TabPaper.SetTopCornerRadius(WorkAreaRadius);
        TabPaper.EnsureCoverage(clampedW, h);
        TabPaper.SetPhase(clampedX - sheet.X, tab.Y - sheet.Y);
    }
}
