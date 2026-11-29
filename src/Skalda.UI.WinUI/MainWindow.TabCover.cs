using Skalda.Core.Theming;
using Skalda.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;

namespace Skalda.UI.WinUI;

/// <summary>
/// A page's cover continues on its tab. The cover (gradient, colour, procedural pattern or uploaded picture) is drawn in a layer at the
/// bottom of the tab's own container, under the title and the close button, clipped to the tab's rounded top corners:
/// <list type="bullet">
/// <item>gradients and colours are the same brush as the cover (same angle and colours);</item>
/// <item>patterns and pictures are an <see cref="ImageBrush"/> (<c>UniformToFill</c>) that follows the cover's vertical position;</item>
/// <item>on the active tab the cover shows at full strength (the tab is raised with the sheet); on an inactive tab a veil in the chrome's
/// tone (30 %, 18 % under the pointer) quietens it while the picture stays recognisable;</item>
/// <item>the title and × read at WCAG AA (4.5:1) or better on any cover: the cover's tone is measured (pictures once per SHA-256),
/// the text colour (white or near-black) and a soft scrim under the text are chosen by <see cref="TabCoverStyles.Compute"/>.</item>
/// </list>
/// Removing the cover gives the tab back its usual look (page colour or the shared page surface, plus the paper texture); changing,
/// replacing or moving the cover updates the tab at once.
/// </summary>
public sealed partial class MainWindow
{
    private sealed class TabCoverParts
    {
        public required Grid Layer { get; init; }
        public required Border Fill { get; init; }
        public required Border Veil { get; init; }
        public required Border Scrim { get; init; }
        public bool PointerOver { get; set; }
        public string? Source { get; set; }
        public double ImageHeight { get; set; }
        public double ImageWidth { get; set; }
        public Color? Text { get; set; }
        public string? CoverValue { get; set; }
        /// <summary>The template's selected fill (it reaches 1 DIP below the tab, into the seam with the sheet) and its cover brush.</summary>
        public Microsoft.UI.Xaml.Shapes.Path? SelectedPath { get; set; }
        public Brush? PathFill { get; set; }
    }

    /// <summary>Selected fills painted with their page's cover instead of the page surface.</summary>
    private readonly Dictionary<Microsoft.UI.Xaml.Shapes.Path, Brush> _coverPathFills = [];

    private readonly Dictionary<TabViewItem, TabCoverParts> _tabCovers = [];

    /// <summary>How far the active tab's cover reaches below the tab (over the seam between the tab and the sheet).</summary>
    internal const double ActiveTabCoverOverlap = 2;

    private static readonly string[] CoverForegroundKeys =
    [
        "TabViewItemHeaderForeground", "TabViewItemHeaderForegroundSelected", "TabViewItemHeaderForegroundPointerOver", "TabViewItemHeaderForegroundPressed",
        "TabViewItemIconForeground", "TabViewItemIconForegroundSelected", "TabViewItemIconForegroundPointerOver", "TabViewItemIconForegroundPressed",
        "TabViewItemHeaderCloseButtonForeground", "TabViewItemHeaderCloseButtonForegroundPointerOver", "TabViewItemHeaderCloseButtonForegroundPressed",
        "TabViewItemHeaderSelectedCloseButtonForeground", "TabViewItemHeaderPointerOverCloseButtonForeground", "TabViewItemHeaderPressedCloseButtonForeground",
    ];

    /// <summary>Hooks a tab for its cover: pointer state (for the hover veil) and cleanup.</summary>
    private void HookTabCover(TabViewItem item)
    {
        item.PointerEntered += (_, _) => SetCoverHover(item, true);
        item.PointerExited += (_, _) => SetCoverHover(item, false);
        item.PointerCanceled += (_, _) => SetCoverHover(item, false);
        item.SizeChanged += (_, _) => { if (_tabCovers.TryGetValue(item, out var p)) PlaceTabCover(item, p); };
        item.Unloaded += (_, _) => RemoveTabCover(item);
    }

    private void SetCoverHover(TabViewItem item, bool over)
    {
        if (!_tabCovers.TryGetValue(item, out var parts) || parts.PointerOver == over) return;
        parts.PointerOver = over;
        if (_tabItems.TryGetValue(item, out var tab)) ApplyTabCover(item, tab);
    }

    /// <summary>Draws (or removes) the cover on one tab, for its current state (active, inactive, under the pointer).</summary>
    private void ApplyTabCover(TabViewItem item, PageTabViewModel tab)
    {
        var cover = tab.Cover;
        var imagePath = tab.CoverImagePath is { } p && File.Exists(p) ? p : null;
        var container = TabContainerOf(item);
        if (cover is null || container is null || (cover.StartsWith("asset:", StringComparison.Ordinal) && imagePath is null))
        {
            RemoveTabCover(item);
            return;
        }

        if (!_tabCovers.TryGetValue(item, out var parts) || !ReferenceEquals(parts.Layer.Parent, container))
        {
            if (parts is not null && parts.Layer.Parent is Panel old) old.Children.Remove(parts.Layer);
            parts = CreateCoverLayer(container);
            _tabCovers[item] = parts;
        }

        var selected = ReferenceEquals(tab, ViewModel.SelectedTab);
        var dark = RootGrid.ActualTheme == ElementTheme.Dark;
        var kind = Helpers.CoverPaint.KindOf(cover, imagePath);

        // the picture or brush: the same layout as the page's cover (Core CoverGeometry), so the tab shows the piece of the cover that
        // lies right above the page — the active tab and the cover under it are one surface
        var source = imagePath ?? cover;
        if (parts.Source != source)
        {
            parts.Source = source;
            parts.CoverValue = cover;
            parts.PathFill = null;
            parts.ImageWidth = parts.ImageHeight = 0;
            switch (kind)
            {
                case Helpers.CoverPaint.Kind.Picture:
                    var src = Helpers.CoverPaint.PictureSource(cover, imagePath, decodeWidth: 960);
                    var brush = new ImageBrush { Stretch = Stretch.Fill, ImageSource = src };
                    if (src is BitmapImage bmp)
                        bmp.ImageOpened += (_, _) => { parts.ImageWidth = bmp.PixelWidth; parts.ImageHeight = bmp.PixelHeight; PlaceTabCover(item, parts); };
                    else (parts.ImageWidth, parts.ImageHeight) = Helpers.CoverPaint.PixelSize(src);
                    parts.Fill.Background = brush;
                    if (imagePath is not null) MeasureImageTone(cover, imagePath, item, tab);
                    break;
                case Helpers.CoverPaint.Kind.Gradient:
                    parts.Fill.Background = Helpers.CoverPaint.Gradient(cover, 1000, Views.PageView.CoverHeight, (0, 0));
                    break;
                default:
                    parts.Fill.Background = Helpers.Bind.CoverBrush(cover);
                    break;
            }
        }
        // the active tab's cover reaches 2 DIP below the tab, over the hairline where the selected fill meets the sheet, so the tab runs
        // straight into the cover with no light line between them
        var pad = container.Padding;
        var bottom = selected ? -pad.Bottom - ActiveTabCoverOverlap : -pad.Bottom;
        if (Math.Abs(parts.Layer.Margin.Bottom - bottom) > 0.01) parts.Layer.Margin = new Thickness(-pad.Left, -pad.Top, -pad.Right, bottom);
        CoverSelectedFill(item, parts, selected);
        PlaceTabCover(item, parts);

        // the veil: none on the active tab, the chrome's tone on inactive ones (lighter under the pointer)
        var veilOpacity = selected ? 0 : parts.PointerOver ? TabCoverStyles.InactiveVeilHover : TabCoverStyles.InactiveVeil;
        var veilColor = TabCoverStyles.VeilColor(dark);
        parts.Veil.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * veilOpacity), veilColor.R, veilColor.G, veilColor.B));

        // legibility: active solid/gradient cover tabs NEVER apply a dark scrim overlay; AdaptiveContrastEngine selects crisp
        // WCAG AA ink directly against the sampled band pixels. Inactive tabs retain the chrome veil; uploaded photos/patterns keep scrim if needed.
        var tone = CoverToneOf(cover) ?? CoverTone.Uniform(0.18);
        TabCoverStyle style;
        if (selected && kind is Helpers.CoverPaint.Kind.Color or Helpers.CoverPaint.Kind.Gradient)
        {
            IReadOnlyCollection<Rgb>? band = null;
            if (kind == Helpers.CoverPaint.Kind.Gradient && cover.StartsWith("gradient:", StringComparison.Ordinal) && int.TryParse(cover[9..], out var gn))
                band = CoverGradients.SampleTabBand(gn, _sheet?.ActualWidth ?? 1000, Views.PageView.CoverHeight);
            else if (cover.StartsWith("color:", StringComparison.Ordinal) && Rgb.TryParse(cover[6..], out var colRgb))
                band = [colRgb];
            style = AdaptiveContrastEngine.ComputeActiveNoScrimTabStyle(tone, band);
        }
        else
        {
            bool? textured = kind is Helpers.CoverPaint.Kind.Color or Helpers.CoverPaint.Kind.Gradient ? false : null;
            style = TabCoverStyles.Compute(tone, veilOpacity, veilColor, textured: textured);
        }
        parts.Scrim.Background = ScrimBrush(style, selected);
        AutomationHelpText(item, tab, style, selected);

        var color = Color.FromArgb(255, style.Text.R, style.Text.G, style.Text.B);
        var text = new SolidColorBrush(color);
        if (parts.Text != color)
        {
            parts.Text = color;
            foreach (var key in CoverForegroundKeys) item.Resources[key] = Helpers.ThemeResolver.CloneBrush(text);
            ReresolveTabStates(item);
        }
        item.Foreground = text;
        SetTabTextForeground(item, text);
        parts.Layer.Visibility = Visibility.Visible;
    }

    /// <summary>The visual states read their brushes when the template loads: a quick theme flip makes them pick up the tab's own ones.</summary>
    private void ReresolveTabStates(TabViewItem item)
    {
        var dark = RootGrid.ActualTheme == ElementTheme.Dark;
        item.RequestedTheme = dark ? ElementTheme.Light : ElementTheme.Dark;
        item.RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
        if (Descendants(item).OfType<Microsoft.UI.Xaml.Shapes.Path>().FirstOrDefault(p => p.Name == "SelectedBackgroundPath") is { } path) KeepSelectedFill(path);
        if (TabContainerOf(item) is { } container) KeepContainerClear(item, container);
    }

    /// <summary>The icon, the title and the close button take the cover's text colour in every state (null = the theme's own).</summary>
    private static void SetTabTextForeground(TabViewItem item, Brush? brush)
    {
        foreach (var d in Descendants(item))
        {
            switch (d)
            {
                case TextBlock tb when brush is null: tb.ClearValue(TextBlock.ForegroundProperty); break;
                case TextBlock tb: tb.Foreground = brush; break;
                case Button { Name: "CloseButton" } b when brush is null: b.ClearValue(Control.ForegroundProperty); break;
                case Button { Name: "CloseButton" } b: b.Foreground = brush; break;
            }
        }
    }

    /// <summary>The cover's tone: from its value (gradient, colour, pattern) or the cached measurement of its picture.</summary>
    private static CoverTone? CoverToneOf(string cover) =>
        cover.StartsWith("asset:", StringComparison.Ordinal) ? CoverToneAnalyzer.Cached(cover[6..]) : CoverToneAnalyzer.ForValue(cover);

    /// <summary>A soft band under the text: full strength over the middle text band, fading cleanly to zero at the seam when active.</summary>
    private static Brush ScrimBrush(TabCoverStyle style, bool active)
    {
        if (style.ScrimOpacity <= 0) return new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        Color C(double a) => Color.FromArgb((byte)Math.Round(255 * Math.Clamp(a, 0, 1)), style.Scrim.R, style.Scrim.G, style.Scrim.B);
        var b = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(0, 1) };
        if (active)
        {
            b.GradientStops.Add(new GradientStop { Offset = 0, Color = C(0) });
            b.GradientStops.Add(new GradientStop { Offset = 0.22, Color = C(style.ScrimOpacity) });
            b.GradientStops.Add(new GradientStop { Offset = 0.72, Color = C(style.ScrimOpacity) });
            b.GradientStops.Add(new GradientStop { Offset = 0.86, Color = C(0) });
            b.GradientStops.Add(new GradientStop { Offset = 1, Color = C(0) });
            return b;
        }
        b.GradientStops.Add(new GradientStop { Offset = 0, Color = C(style.ScrimOpacity * 0.55) });
        b.GradientStops.Add(new GradientStop { Offset = 0.25, Color = C(style.ScrimOpacity) });
        b.GradientStops.Add(new GradientStop { Offset = 0.8, Color = C(style.ScrimOpacity) });
        b.GradientStops.Add(new GradientStop { Offset = 1, Color = C(style.ScrimOpacity * 0.55) });
        return b;
    }

    /// <summary>For tests and screen readers' "help text": which cover the tab shows and the contrast of its title.</summary>
    private static void AutomationHelpText(TabViewItem item, PageTabViewModel tab, TabCoverStyle style, bool selected) =>
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(item,
            $"cover={(tab.Cover ?? "").Split(':')[0]};state={(selected ? "active" : "inactive")};contrast={style.Contrast.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)};text={(style.LightText ? "light" : "dark")}");

    private static TabCoverParts CreateCoverLayer(Grid container)
    {
        var fill = new Border();
        var veil = new Border();
        var scrim = new Border();
        var pad = container.Padding;
        var layer = new Grid
        {
            Name = "SkaldaTabCover",
            IsHitTestVisible = false,
            CornerRadius = container.CornerRadius == default ? new CornerRadius(8, 8, 0, 0) : container.CornerRadius,
            // the container pads its icon, title and close button: the cover reaches past that padding, to the tab's own edges
            Margin = new Thickness(-pad.Left, -pad.Top, -pad.Right, -pad.Bottom),
        };
        layer.Children.Add(fill);
        layer.Children.Add(veil);
        layer.Children.Add(scrim);
        // over the container's own background, under the icon, the title and the close button (all its columns and rows)
        Grid.SetColumnSpan(layer, Math.Max(1, container.ColumnDefinitions.Count));
        Grid.SetRowSpan(layer, Math.Max(1, container.RowDefinitions.Count));
        container.Children.Insert(0, layer);
        return new TabCoverParts { Layer = layer, Fill = fill, Veil = veil, Scrim = scrim };
    }

    private readonly Dictionary<PageTabViewModel, WeakReference<Views.PageView>> _coverPages = [];

    /// <summary>A page laid its cover out again (size, picture, position): its tab follows.</summary>
    private void PageView_CoverLayoutChanged(object? sender, PageTabViewModel tab)
    {
        if (sender is not Views.PageView page || _windowClosed) return;
        _coverPages[tab] = new WeakReference<Views.PageView>(page);
        foreach (var (item, parts) in _tabCovers.ToList())
            if (_tabItems.TryGetValue(item, out var t) && ReferenceEquals(t, tab)) PlaceTabCover(item, parts);
    }

    /// <summary>
    /// The cover box the tab continues (width and height in page coordinates) and the tab's top-left in those coordinates. The page's own
    /// box when it is on screen; otherwise the sheet's (every page is as wide as the sheet unless a side panel is open).
    /// </summary>
    private (double W, double H, (double X, double Y) Origin)? TabCoverFrame(TabViewItem item, TabCoverParts parts)
    {
        if (_sheet is null || !_tabItems.TryGetValue(item, out var tab)) return null;
        try
        {
            if (_coverPages.TryGetValue(tab, out var weak) && weak.TryGetTarget(out var page) && page.IsLoaded && page.XamlRoot is not null)
            {
                var (w, h) = page.CoverBox;
                var o = parts.Layer.TransformToVisual(page.CoverOrigin).TransformPoint(new Windows.Foundation.Point(0, 0));
                if (w > 0) return (w, h, (o.X, o.Y));
            }
            var s = parts.Layer.TransformToVisual(_sheet).TransformPoint(new Windows.Foundation.Point(0, 0));
            return (Math.Max(1, _sheet.ActualWidth), Views.PageView.CoverHeight, (s.X, s.Y));
        }
        catch (ArgumentException) { return null; }
    }

    /// <summary>Anchors the tab's piece of the cover: the gradient's line or the picture's rectangle, moved into the tab's coordinates.</summary>
    private void PlaceTabCover(TabViewItem item, TabCoverParts parts)
    {
        if (TabCoverFrame(item, parts) is not { } f) return;
        var lw = parts.Layer.ActualWidth > 0 ? parts.Layer.ActualWidth : item.ActualWidth;
        var lh = parts.Layer.ActualHeight > 0 ? parts.Layer.ActualHeight : item.ActualHeight;
        switch (parts.Fill.Background)
        {
            case LinearGradientBrush g when g.MappingMode == BrushMappingMode.Absolute:
                Helpers.CoverPaint.MoveGradient(g, f.W, f.H, f.Origin);
                break;
            case ImageBrush b when parts.ImageWidth > 0 && parts.ImageHeight > 0:
                Helpers.CoverPaint.PlacePicture(b, Helpers.CoverPaint.PictureRect(f.W, f.H, (parts.ImageWidth, parts.ImageHeight), CoverOffsetOf(item), f.Origin), lw, lh);
                break;
        }
        // the selected fill: the same piece, in the path's own coordinates (its geometry's bounds)
        if (_tabItems.TryGetValue(item, out var tab) && ReferenceEquals(tab, ViewModel.SelectedTab) && parts.SelectedPath is null)
            CoverSelectedFill(item, parts, selected: true);
        if (parts.PathFill is null || parts.SelectedPath is not { Data: { } data } path || path.ActualWidth <= 0) return;
        try
        {
            var d = path.TransformToVisual(parts.Layer).TransformPoint(new Windows.Foundation.Point(0, 0));
            var bounds = data.Bounds;
            var origin = (f.Origin.X + d.X + bounds.X, f.Origin.Y + d.Y + bounds.Y);
            switch (parts.PathFill)
            {
                case LinearGradientBrush g:
                    Helpers.CoverPaint.MoveGradient(g, f.W, f.H, origin);
                    break;
                case ImageBrush b when parts.ImageWidth > 0 && parts.ImageHeight > 0:
                    Helpers.CoverPaint.PlacePicture(b, Helpers.CoverPaint.PictureRect(f.W, f.H, (parts.ImageWidth, parts.ImageHeight), CoverOffsetOf(item), origin), bounds.Width, bounds.Height);
                    break;
            }
        }
        catch (ArgumentException) { }
    }

    private double CoverOffsetOf(TabViewItem item) => _tabItems.TryGetValue(item, out var tab) && tab.HasImageCover ? tab.CoverOffset : 0;

    /// <summary>Re-anchors every tab's cover (the strip moved, scrolled or resized).</summary>
    private void PlaceTabCovers()
    {
        foreach (var (item, parts) in _tabCovers) PlaceTabCover(item, parts);
    }

    /// <summary>
    /// The active tab's selected fill (WinUI's path under the tab, which also fills the 1 DIP seam where the tab meets the sheet) takes
    /// the same cover piece, so no light or dark hairline separates the tab from the cover; inactive or uncovered, it is the page surface.
    /// </summary>
    private void CoverSelectedFill(TabViewItem item, TabCoverParts parts, bool selected)
    {
        parts.SelectedPath ??= EnsureSelectedPathHooked(item);
        if (parts.SelectedPath is not { } path) return;
        if (!selected)
        {
            if (_coverPathFills.Remove(path)) KeepSelectedFill(path);
            return;
        }
        parts.PathFill ??= parts.Fill.Background switch
        {
            LinearGradientBrush when parts.CoverValue is { } c => Helpers.CoverPaint.Gradient(c, 1000, Views.PageView.CoverHeight, (0, 0)),
            ImageBrush b => new ImageBrush { ImageSource = b.ImageSource, Stretch = Stretch.Fill },
            SolidColorBrush s => new SolidColorBrush(s.Color),
            _ => null,
        };
        if (parts.PathFill is null) return;
        _coverPathFills[path] = parts.PathFill;
        KeepSelectedFill(path);
    }

    private void RemoveTabCover(TabViewItem item)
    {
        if (_tabCovers.TryGetValue(item, out var old) && old.SelectedPath is { } oldPath && _coverPathFills.Remove(oldPath)) KeepSelectedFill(oldPath);
        var had = _tabCovers.Remove(item, out var parts);
        if (had && parts!.Layer.Parent is Panel panel) panel.Children.Remove(parts.Layer);
        // Defensively purge any recycled cover layers or selected-path entries still attached to this container.
        if (TabContainerOf(item) is { } container)
        {
            foreach (var orphan in container.Children.OfType<Grid>().Where(g => g.Name == "SkaldaTabCover").ToList())
                container.Children.Remove(orphan);
            KeepContainerClear(item, container);
        }
        if (Descendants(item).OfType<Microsoft.UI.Xaml.Shapes.Path>().FirstOrDefault(p => p.Name == "SelectedBackgroundPath") is { } path)
        {
            _coverPathFills.Remove(path);
            KeepSelectedFill(path);
        }
        foreach (var key in CoverForegroundKeys)
        {
            item.Resources.Remove(key);
            foreach (var rd in item.Resources.ThemeDictionaries.Values.OfType<ResourceDictionary>())
                rd.Remove(key);
        }
        item.ClearValue(Control.ForegroundProperty);
        if (had)
        {
            SetTabTextForeground(item, null);
            ReresolveTabStates(item);
        }
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(item, "cover=none");
    }

    private readonly HashSet<string> _measuring = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Measures an uploaded cover's tone once per SHA-256 (decoded to at most 128 px on a worker, then cached in Core), and re-styles
    /// every tab that shows it.
    /// </summary>
    private async void MeasureImageTone(string cover, string path, TabViewItem item, PageTabViewModel tab)
    {
        if (!cover.StartsWith("asset:", StringComparison.Ordinal)) return;
        var hash = cover[6..];
        if (CoverToneAnalyzer.Cached(hash) is not null || !_measuring.Add(hash)) return;
        try
        {
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            using var stream = await file.OpenReadAsync();
            var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
            var max = Math.Max(decoder.PixelWidth, decoder.PixelHeight);
            var k = max > 128 ? 128.0 / max : 1.0;
            var w = (uint)Math.Max(1, Math.Round(decoder.PixelWidth * k));
            var h = (uint)Math.Max(1, Math.Round(decoder.PixelHeight * k));
            var transform = new Windows.Graphics.Imaging.BitmapTransform { ScaledWidth = w, ScaledHeight = h, InterpolationMode = Windows.Graphics.Imaging.BitmapInterpolationMode.Fant };
            var data = await decoder.GetPixelDataAsync(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Straight, transform,
                Windows.Graphics.Imaging.ExifOrientationMode.RespectExifOrientation, Windows.Graphics.Imaging.ColorManagementMode.ColorManageToSRgb);
            var pixels = data.DetachPixelData();
            await Task.Run(() => CoverToneAnalyzer.Measure(hash, pixels, (int)w, (int)h));
        }
        catch (Exception ex)
        {
            Skalda.Core.Diagnostics.Log.Info($"Cover tone not measured ({ex.Message}); the tab uses the safe default");
            return;
        }
        finally { _measuring.Remove(hash); }
        if (_windowClosed) return;
        foreach (var (i, t) in _tabItems.ToList())
            if (t.Cover == cover) ApplyTabCover(i, t);
    }

    /// <summary>Re-styles every tab's cover (selection, theme or transparency changed).</summary>
    private void RefreshTabCovers()
    {
        foreach (var (item, tab) in _tabItems.ToList()) ApplyTabCover(item, tab);
    }
}
