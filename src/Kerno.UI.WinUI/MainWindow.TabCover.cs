using Kerno.Core.Theming;
using Kerno.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;

namespace Kerno.UI.WinUI;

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
    }

    private readonly Dictionary<TabViewItem, TabCoverParts> _tabCovers = [];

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
        item.SizeChanged += (_, _) => { if (_tabCovers.TryGetValue(item, out var p)) PositionCoverImage(item, p); };
        item.Unloaded += (_, _) => _tabCovers.Remove(item);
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

        // the picture or brush
        var source = imagePath ?? cover;
        if (parts.Source != source)
        {
            parts.Source = source;
            if (imagePath is not null)
            {
                var bmp = new BitmapImage { DecodePixelWidth = 480, DecodePixelType = DecodePixelType.Logical };
                var brush = new ImageBrush { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Top, ImageSource = bmp };
                bmp.ImageOpened += (_, _) =>
                {
                    parts.ImageWidth = bmp.PixelWidth;
                    parts.ImageHeight = bmp.PixelHeight;
                    PositionCoverImage(item, parts);
                };
                bmp.UriSource = new Uri(imagePath);
                parts.Fill.Background = brush;
                MeasureImageTone(cover, imagePath, item, tab);
            }
            else
            {
                var brush = Helpers.Bind.CoverBrush(cover);
                // a pattern is shared between covers: give the tab its own brush so its position never moves the page's cover
                if (brush is ImageBrush shared) brush = new ImageBrush { ImageSource = shared.ImageSource, Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Top };
                parts.Fill.Background = brush;
                if (brush is ImageBrush { ImageSource: WriteableBitmap wb }) { parts.ImageWidth = wb.PixelWidth; parts.ImageHeight = wb.PixelHeight; }
            }
        }
        PositionCoverImage(item, parts);

        // the veil: none on the active tab, the chrome's tone on inactive ones (lighter under the pointer)
        var veilOpacity = selected ? 0 : parts.PointerOver ? TabCoverStyles.InactiveVeilHover : TabCoverStyles.InactiveVeil;
        var veilColor = TabCoverStyles.VeilColor(dark);
        parts.Veil.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * veilOpacity), veilColor.R, veilColor.G, veilColor.B));

        // legibility: text colour and scrim from the cover's measured tone (a picture not measured yet counts as mid-grey, the safe case)
        var tone = CoverToneOf(cover) ?? CoverTone.Uniform(0.18);
        var style = TabCoverStyles.Compute(tone, veilOpacity, veilColor);
        parts.Scrim.Background = ScrimBrush(style);
        AutomationHelpText(item, tab, style, selected);

        var color = Color.FromArgb(255, style.Text.R, style.Text.G, style.Text.B);
        var text = new SolidColorBrush(color);
        if (parts.Text != color)
        {
            parts.Text = color;
            foreach (var key in CoverForegroundKeys) item.Resources[key] = text;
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
        item.RequestedTheme = ElementTheme.Default;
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

    /// <summary>A soft band under the text: full strength over the middle of the tab, fading towards its top and bottom.</summary>
    private static Brush ScrimBrush(TabCoverStyle style)
    {
        if (style.ScrimOpacity <= 0) return new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        Color C(double a) => Color.FromArgb((byte)Math.Round(255 * Math.Clamp(a, 0, 1)), style.Scrim.R, style.Scrim.G, style.Scrim.B);
        var b = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(0, 1) };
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

    /// <summary>
    /// The picture fills the tab (UniformToFill) and is moved like the page's cover: offset 0 shows its top, 1 its bottom, 0.5 its
    /// middle. The overflow is computed from the picture's size and the tab's.
    /// </summary>
    private void PositionCoverImage(TabViewItem item, TabCoverParts parts)
    {
        if (parts.Fill.Background is not ImageBrush brush || parts.ImageWidth <= 0 || parts.ImageHeight <= 0) return;
        var w = Math.Max(1, parts.Layer.ActualWidth > 0 ? parts.Layer.ActualWidth : item.ActualWidth);
        var h = Math.Max(1, parts.Layer.ActualHeight > 0 ? parts.Layer.ActualHeight : item.ActualHeight);
        var scale = Math.Max(w / parts.ImageWidth, h / parts.ImageHeight);
        var overflow = Math.Max(0, parts.ImageHeight * scale - h);
        var offset = _tabItems.TryGetValue(item, out var tab) && tab.HasImageCover ? tab.CoverOffset : 0.5;
        brush.Transform = new TranslateTransform { Y = -overflow * Math.Clamp(offset, 0, 1) };
    }

    private void RemoveTabCover(TabViewItem item)
    {
        var had = _tabCovers.Remove(item, out var parts);
        if (had && parts!.Layer.Parent is Panel panel) panel.Children.Remove(parts.Layer);
        foreach (var key in CoverForegroundKeys) item.Resources.Remove(key);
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
            Kerno.Core.Diagnostics.Log.Info($"Cover tone not measured ({ex.Message}); the tab uses the safe default");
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
