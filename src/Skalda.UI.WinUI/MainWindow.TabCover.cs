using Skalda.Core.Theming;
using Skalda.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;

namespace Skalda.UI.WinUI;

/// <summary>
/// Projects a page's cover seamlessly into its tab spine (<c>SkaldaTabCover</c>) with unified
/// <see cref="CoverGeometry.ShellCornerRadius"/> (10 DIP) top corners on every child layer + GPU Composition clip
/// so zero sharp rectangular triangles can ever bleed outside the rounded spine.
/// </summary>
public sealed partial class MainWindow
{
    private sealed class TabCoverParts
    {
        public required Grid Layer { get; init; }
        public required Border Fill { get; init; }
        public required Border Night { get; init; }
        public required Border Veil { get; init; }
        public required Border Scrim { get; init; }
        public bool PointerOver { get; set; }
        public string? Source { get; set; }
        public double ImageHeight { get; set; }
        public double ImageWidth { get; set; }
        public Color? Text { get; set; }
        public string? CoverValue { get; set; }
        public BitmapImage? HookedBitmap { get; set; }
        public RoutedEventHandler? ImageOpenedHandler { get; set; }
        public ExceptionRoutedEventHandler? ImageFailedHandler { get; set; }
    }

    private readonly Dictionary<TabViewItem, TabCoverParts> _tabCovers = [];
    private readonly HashSet<string> _failedCoverPaths = new(StringComparer.OrdinalIgnoreCase);

    private static void DetachBitmapHandlers(TabCoverParts parts)
    {
        if (parts.HookedBitmap is { } bmp)
        {
            if (parts.ImageOpenedHandler is not null) bmp.ImageOpened -= parts.ImageOpenedHandler;
            if (parts.ImageFailedHandler is not null) bmp.ImageFailed -= parts.ImageFailedHandler;
            parts.HookedBitmap = null;
            parts.ImageOpenedHandler = null;
            parts.ImageFailedHandler = null;
        }
    }

    /// <summary>How far the active tab's cover reaches below the tab (over the seam between the tab and the sheet).</summary>
    internal const double ActiveTabCoverOverlap = 2;

    private static readonly string[] CoverForegroundKeys =
    [
        "TabViewItemHeaderForeground", "TabViewItemHeaderForegroundSelected", "TabViewItemHeaderForegroundPointerOver", "TabViewItemHeaderForegroundPressed",
        "TabViewItemIconForeground", "TabViewItemIconForegroundSelected", "TabViewItemIconForegroundPointerOver", "TabViewItemIconForegroundPressed",
        "TabViewItemHeaderCloseButtonForeground", "TabViewItemHeaderCloseButtonForegroundPointerOver", "TabViewItemHeaderCloseButtonForegroundPressed",
        "TabViewItemHeaderSelectedCloseButtonForeground", "TabViewItemHeaderPointerOverCloseButtonForeground", "TabViewItemHeaderPressedCloseButtonForeground",
    ];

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

    private static bool IsReadableNonEmptyFile(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
        try { return new FileInfo(path).Length > 0; }
        catch { return false; }
    }

    private void ApplyTabCover(TabViewItem item, PageTabViewModel tab)
    {
        var cover = tab.Cover;
        var imagePath = IsReadableNonEmptyFile(tab.CoverImagePath) && !_failedCoverPaths.Contains(tab.CoverImagePath!)
            ? tab.CoverImagePath
            : null;
        var host = TabSpineOf(item) ?? TabContainerOf(item);
        if (cover is null || host is null || (cover.StartsWith("asset:", StringComparison.Ordinal) && imagePath is null))
        {
            RemoveTabCover(item);
            return;
        }

        if (!_tabCovers.TryGetValue(item, out var parts) || !ReferenceEquals(parts.Layer.Parent, host))
        {
            if (parts is not null && parts.Layer.Parent is Panel old) old.Children.Remove(parts.Layer);
            parts = CreateCoverLayer(host);
            _tabCovers[item] = parts;
        }

        foreach (var state in TabStates)
            SetTabThemeResource(item, "TabViewItemHeaderBackground" + state, ClearBrush);

        var selected = ReferenceEquals(tab, ViewModel.SelectedTab);
        var dark = IsResolvedDark;
        var kind = Helpers.CoverPaint.KindOf(cover, imagePath);

        var source = imagePath ?? cover;
        if (parts.Source != source)
        {
            DetachBitmapHandlers(parts);
            parts.Source = source;
            parts.CoverValue = cover;
            parts.ImageWidth = parts.ImageHeight = 0;
            switch (kind)
            {
                case Helpers.CoverPaint.Kind.Picture:
                    var src = Helpers.CoverPaint.PictureSource(cover, imagePath, decodeWidth: 1280);
                    var brush = new ImageBrush { Stretch = Stretch.Fill, ImageSource = src };
                    if (src is BitmapImage bmp)
                    {
                        if (bmp.PixelWidth > 0 && bmp.PixelHeight > 0)
                        {
                            parts.ImageWidth = bmp.PixelWidth;
                            parts.ImageHeight = bmp.PixelHeight;
                        }
                        else
                        {
                            RoutedEventHandler? onOpen = null;
                            ExceptionRoutedEventHandler? onFail = null;
                            onOpen = (_, _) =>
                            {
                                DetachBitmapHandlers(parts);
                                parts.ImageWidth = bmp.PixelWidth;
                                parts.ImageHeight = bmp.PixelHeight;
                                if (!_windowClosed &&
                                    _tabCovers.TryGetValue(item, out var cur) &&
                                    ReferenceEquals(cur, parts) &&
                                    _tabItems.TryGetValue(item, out var curTab))
                                {
                                    // Atomically reveal decoded image and switch contrast-adapted tab text in the same frame
                                    ApplyTabCover(item, curTab);
                                }
                            };
                            onFail = (_, _) =>
                            {
                                DetachBitmapHandlers(parts);
                                if (imagePath is not null) _failedCoverPaths.Add(imagePath);
                                if (!_windowClosed && _tabItems.TryGetValue(item, out var curTab))
                                {
                                    RemoveTabCover(item);
                                    ApplyTabColour(item, curTab);
                                    if (ReferenceEquals(curTab, ViewModel.SelectedTab))
                                        PageHost.Background = ClearBrush;
                                }
                            };
                            parts.HookedBitmap = bmp;
                            parts.ImageOpenedHandler = onOpen;
                            parts.ImageFailedHandler = onFail;
                            bmp.ImageOpened += onOpen;
                            bmp.ImageFailed += onFail;
                        }
                    }
                    else (parts.ImageWidth, parts.ImageHeight) = Helpers.CoverPaint.PixelSize(src);
                    parts.Fill.Background = brush;
                    if (imagePath is not null) MeasureImageTone(cover, imagePath, item, tab);
                    break;
                default:
                    parts.Fill.Background = Helpers.Bind.CoverBrush(cover);
                    break;
            }
        }

        if (parts.Layer.Margin != default)
            parts.Layer.Margin = new Thickness(0);

        // Do not flip tab foreground to dark-on-dark before an async photo cover bitmap finishes decoding;
        // once ImageOpened fires, ApplyTabCover reveals the image and switches text color atomically in one frame.
        var pictureStillDecoding = kind == Helpers.CoverPaint.Kind.Picture && (parts.ImageWidth <= 0 || parts.ImageHeight <= 0);
        if (pictureStillDecoding)
        {
            parts.Layer.Visibility = Visibility.Collapsed;
            return;
        }

        PlaceTabCover(item, parts);

        parts.Night.Background = Helpers.CoverPaint.Night(cover, dark);
        var veilOpacity = selected ? 0 : parts.PointerOver ? TabCoverStyles.InactiveVeilHover : TabCoverStyles.InactiveVeil;
        var veilColor = TabCoverStyles.VeilColor(dark);
        var veilBrush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * veilOpacity), veilColor.R, veilColor.G, veilColor.B));
        parts.Veil.Background = veilBrush;
        SetTabTailCoverColor(item, ComputeCoveredTailColor(cover, parts.Fill.Background, veilColor, veilOpacity));

        var tone = CoverToneOf(cover) ?? CoverTone.Uniform(0.18);
        TabCoverStyle style;
        if (selected && kind == Helpers.CoverPaint.Kind.Color)
        {
            IReadOnlyCollection<Rgb>? band = cover.StartsWith("color:", StringComparison.Ordinal) && Rgb.TryParse(cover[6..], out var colRgb)
                ? [colRgb]
                : null;
            style = AdaptiveContrastEngine.ComputeActiveNoScrimTabStyle(tone, band);
        }
        else if (selected && ConceptACovers.ResolveOrFallback(cover) is { } artDef)
        {
            // Concept A art covers have calm, uniform top bands so active tab ink reads >= 4.5:1 with zero heavy dark scrim
            style = AdaptiveContrastEngine.ComputeActiveNoScrimTabStyle(tone, [artDef.Top, artDef.Mid]);
        }
        else
        {
            bool? textured = kind == Helpers.CoverPaint.Kind.Color ? false : null;
            style = TabCoverStyles.Compute(tone, veilOpacity, veilColor, textured: textured);
        }
        if (dark) style = TabCoverStyles.Compute(CoverTone.Uniform(0.10));
        parts.Scrim.Background = ScrimBrush(style, selected);
        AutomationHelpText(item, tab, style, selected);

        var color = Color.FromArgb(255, style.Text.R, style.Text.G, style.Text.B);
        var text = new SolidColorBrush(color);
        if (parts.Text != color)
        {
            parts.Text = color;
            foreach (var key in CoverForegroundKeys) SetTabThemeResource(item, key, Helpers.ThemeResolver.CloneBrush(text));
            ReresolveTabStates(item);
        }
        SetTabTextForeground(item, text);
        parts.Layer.Visibility = Visibility.Visible;
    }

    private void ReresolveTabStates(TabViewItem item)
    {
        var dark = IsResolvedDark;
        item.RequestedTheme = dark ? ElementTheme.Light : ElementTheme.Dark;
        item.RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
    }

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

    private static CoverTone? CoverToneOf(string cover) =>
        cover.StartsWith("asset:", StringComparison.Ordinal) ? CoverToneAnalyzer.Cached(cover[6..]) : CoverToneAnalyzer.ForValue(cover);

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

    private static void AutomationHelpText(TabViewItem item, PageTabViewModel tab, TabCoverStyle style, bool selected) =>
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(item,
            $"cover={(tab.Cover ?? "").Split(':')[0]};state={(selected ? "active" : "inactive")};contrast={style.Contrast.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)};text={(style.LightText ? "light" : "dark")}");

    private static TabCoverParts CreateCoverLayer(Grid host)
    {
        var topCorners = new CornerRadius(WorkAreaRadius, WorkAreaRadius, 0, 0);
        var fill = new Border { CornerRadius = topCorners };
        var night = new Border { CornerRadius = topCorners };
        var veil = new Border { CornerRadius = topCorners };
        var scrim = new Border { CornerRadius = topCorners };
        var layer = new Grid
        {
            Name = "SkaldaTabCover",
            IsHitTestVisible = false,
            CornerRadius = topCorners,
            Margin = new Thickness(0),
        };
        layer.SizeChanged += (_, e) => ClipTopRoundedElement(layer, e.NewSize, extraBottom: 0);
        layer.Children.Add(fill);
        layer.Children.Add(night);
        layer.Children.Add(veil);
        layer.Children.Add(scrim);
        Grid.SetColumnSpan(layer, Math.Max(1, host.ColumnDefinitions.Count));
        Grid.SetRowSpan(layer, Math.Max(1, host.RowDefinitions.Count));
        host.Children.Insert(0, layer);
        return new TabCoverParts { Layer = layer, Fill = fill, Night = night, Veil = veil, Scrim = scrim };
    }

    private readonly Dictionary<PageTabViewModel, WeakReference<Views.PageView>> _coverPages = [];

    private void PageView_CoverLayoutChanged(object? sender, PageTabViewModel tab)
    {
        if (sender is not Views.PageView page || _windowClosed) return;
        _coverPages[tab] = new WeakReference<Views.PageView>(page);
        foreach (var (item, parts) in _tabCovers.ToList())
            if (_tabItems.TryGetValue(item, out var t) && ReferenceEquals(t, tab))
            {
                if (parts.Fill.Background is ImageBrush image && page.CoverSource is { } source &&
                    !ReferenceEquals(image.ImageSource, source) && Helpers.CoverPaint.PixelSize(source) is { W: > 0, H: > 0 } size)
                {
                    image.ImageSource = source;
                    (parts.ImageWidth, parts.ImageHeight) = size;
                    QueueSheetShadow();
                }
                PlaceTabCover(item, parts);
            }
    }

    private (double W, double H, (double X, double Y) Origin)? TabCoverFrame(TabViewItem item, TabCoverParts parts)
    {
        if (PageHost.XamlRoot is null || !_tabItems.TryGetValue(item, out var tab)) return null;
        try
        {
            if (_coverPages.TryGetValue(tab, out var weak) && weak.TryGetTarget(out var page) && page.IsLoaded && page.XamlRoot is not null)
            {
                var (w, h) = page.CoverBox;
                var o = parts.Layer.TransformToVisual(page.CoverOrigin).TransformPoint(new Windows.Foundation.Point(0, 0));
                if (w > 0) return (w, h, (o.X, o.Y));
            }
            var s = parts.Layer.TransformToVisual(PageHost).TransformPoint(new Windows.Foundation.Point(0, 0));
            return (Math.Max(1, PageHost.ActualWidth - 20), Views.PageView.CoverHeight, (s.X - 10, s.Y));
        }
        catch (ArgumentException) { return null; }
    }

    private void PlaceTabCover(TabViewItem item, TabCoverParts parts)
    {
        if (TabCoverFrame(item, parts) is not { } f) return;
        var lw = parts.Layer.ActualWidth > 0 ? parts.Layer.ActualWidth : item.ActualWidth;
        var lh = parts.Layer.ActualHeight > 0 ? parts.Layer.ActualHeight : item.ActualHeight + TabTailHeight;
        ClipTopRoundedElement(parts.Layer, new Windows.Foundation.Size(lw, lh), extraBottom: 0);
        switch (parts.Fill.Background)
        {
            case ImageBrush b when parts.ImageWidth > 0 && parts.ImageHeight > 0:
                Helpers.CoverPaint.PlacePicture(b, Helpers.CoverPaint.PictureRect(f.W, f.H, (parts.ImageWidth, parts.ImageHeight), CoverOffsetOf(item), f.Origin), lw, lh);
                break;
        }
    }

    private double CoverOffsetOf(TabViewItem item) => _tabItems.TryGetValue(item, out var tab) && tab.HasImageCover ? tab.CoverOffset : 0;

    private void PlaceTabCovers()
    {
        foreach (var (item, parts) in _tabCovers) PlaceTabCover(item, parts);
    }

    private void RemoveTabCover(TabViewItem item)
    {
        var had = _tabCovers.Remove(item, out var parts);
        if (had && parts is not null)
        {
            DetachBitmapHandlers(parts);
            if (parts.Layer.Parent is Panel panel) panel.Children.Remove(parts.Layer);
        }
        SetTabTailCoverColor(item, null);
        if (TabSpineOf(item) is { } spine)
        {
            foreach (var orphan in spine.Children.OfType<Grid>().Where(g => g.Name == "SkaldaTabCover").ToList())
                spine.Children.Remove(orphan);
        }
        if (TabContainerOf(item) is { } container)
        {
            foreach (var orphan in container.Children.OfType<Grid>().Where(g => g.Name == "SkaldaTabCover").ToList())
                container.Children.Remove(orphan);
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
        try
        {
            foreach (var (i, t) in _tabItems.ToList())
                if (t.Cover == cover) ApplyTabCover(i, t);
            if (ViewModel.SelectedTab?.Cover == cover) ApplySheetColour();
        }
        catch (Exception ex)
        {
            Skalda.Core.Diagnostics.Log.Warning("Applying measured cover tone failed", ex);
        }
    }

    private static Color ComputeCoveredTailColor(string? cover, Brush? fillBrush, Rgb veilColor, double veilOpacity)
    {
        Color baseColor;
        if (ConceptACovers.ResolveOrFallback(cover) is { } artDef)
            baseColor = Color.FromArgb(255, artDef.Top.R, artDef.Top.G, artDef.Top.B);
        else
            baseColor = fillBrush switch
            {
                SolidColorBrush scb => scb.Color,
                LinearGradientBrush lgb when lgb.GradientStops.Count > 0 => lgb.GradientStops[0].Color,
                _ => Helpers.PageSurface.Active.Color,
            };
        if (veilOpacity <= 0.001) return baseColor;
        var a = Math.Clamp(veilOpacity, 0, 1);
        byte Blend(byte bg, byte fg) => (byte)Math.Clamp(Math.Round(bg * (1 - a) + fg * a), 0, 255);
        return Color.FromArgb(255, Blend(baseColor.R, veilColor.R), Blend(baseColor.G, veilColor.G), Blend(baseColor.B, veilColor.B));
    }

    private void RefreshTabCovers()
    {
        foreach (var (item, tab) in _tabItems.ToList()) ApplyTabCover(item, tab);
    }
}
