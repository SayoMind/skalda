using System.Runtime.InteropServices.WindowsRuntime;
using Skalda.Core.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Skalda.UI.WinUI.Views;

/// <summary>
/// The paper texture of the page: one procedural 256×256 tile (<see cref="PaperTexture"/>), drawn once per theme as dark
/// ink (light theme) or light ink (dark theme), repeated by a grid of images that share the bitmap (the GPU keeps one
/// texture). Faint: 3 % in the light theme, 2 % in the dark theme. Never takes input. Shown only when the person keeps
/// "Paper effect on the page" on.
/// </summary>
public sealed partial class PaperLayer : Canvas
{
    private const int Tile = PaperTexture.DefaultSize;
    public const double LightOpacity = 0.022, DarkOpacity = 0.018;
    private static WriteableBitmap? _light, _dark;
    private int _cols, _rows;
    private double _coveredWidth, _coveredHeight, _topCornerRadius;

    /// <summary>Optional rounded top corner radius (DIP) for active-tab paper continuation so no rectangular triangle pokes out.</summary>
    public void SetTopCornerRadius(double radius)
    {
        if (Math.Abs(_topCornerRadius - radius) < 0.01) return;
        _topCornerRadius = Math.Max(0, radius);
        ApplyClip(_coveredWidth, _coveredHeight);
    }

    public PaperLayer()
    {
        IsHitTestVisible = false;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
        SizeChanged += (_, e) => EnsureCoverage(e.NewSize.Width, e.NewSize.Height);
        ActualThemeChanged += (_, _) => ApplyTheme();
        Loaded += (_, _) => { ApplyTheme(); Fill(); };
    }

    /// <summary>Whether the texture is shown (Settings → Appearance → "Paper effect on the page").</summary>
    public bool IsOn
    {
        get => Visibility == Visibility.Visible;
        set
        {
            Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            if (value) Fill();
        }
    }

    internal double CoveredWidth => _coveredWidth;
    internal double CoveredHeight => _coveredHeight;
    internal int TileCount => Children.Count;

    /// <summary>Ensures the tiled surface covers at least (<paramref name="width"/> × <paramref name="height"/>) DIPs.</summary>
    public void EnsureCoverage(double width, double height)
    {
        if (width <= 0 || height <= 0) return;
        _coveredWidth = width;
        _coveredHeight = height;
        ApplyClip(width, height);
        Fill();
    }

    private void ApplyClip(double width, double height)
    {
        if (width <= 0 || height <= 0) return;
        if (_topCornerRadius > 0)
        {
            try
            {
                // Never mix XAML UIElement.Clip with Composition RectangleClip on the same element (WinUI 3 QI crash 0x80004002).
                Clip = null;
                var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(this);
                var r = new System.Numerics.Vector2((float)_topCornerRadius);
                visual.Clip = visual.Compositor.CreateRectangleClip(0, 0, (float)width, (float)height,
                    r, r, System.Numerics.Vector2.Zero, System.Numerics.Vector2.Zero);
                return;
            }
            catch (Exception) { }
        }
        Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, width, height) };
    }

    private static WriteableBitmap Bitmap(bool dark)
    {
        ref var cached = ref dark ? ref _dark : ref _light;
        if (cached is not null) return cached;
        var alpha = PaperTexture.CreateAlpha(Tile);
        var pixels = new byte[Tile * Tile * 4];
        for (var i = 0; i < alpha.Length; i++)
        {
            // premultiplied BGRA: black ink on light pages, white ink on dark pages
            var a = alpha[i];
            var c = dark ? a : (byte)0;
            pixels[i * 4] = c; pixels[i * 4 + 1] = c; pixels[i * 4 + 2] = c; pixels[i * 4 + 3] = a;
        }
        var bmp = new WriteableBitmap(Tile, Tile);
        using (var stream = bmp.PixelBuffer.AsStream()) stream.Write(pixels, 0, pixels.Length);
        bmp.Invalidate();
        cached = bmp;
        return bmp;
    }

    private void ApplyTheme()
    {
        var dark = Helpers.ThemeResolver.IsEffectiveDark(this);
        Opacity = dark ? DarkOpacity : LightOpacity;
        var bmp = Bitmap(dark);
        foreach (var img in Children.OfType<Image>()) img.Source = bmp;
    }

    private double _phaseX, _phaseY;

    /// <summary>
    /// Shifts the tile grid by (<paramref name="x"/>, <paramref name="y"/>) DIPs, so a second layer (the one over the active tab)
    /// continues the page's texture without a seam.
    /// </summary>
    public void SetPhase(double x, double y)
    {
        x = ((x % Tile) + Tile) % Tile;
        y = ((y % Tile) + Tile) % Tile;
        if (Math.Abs(x - _phaseX) < 0.01 && Math.Abs(y - _phaseY) < 0.01) return;
        (_phaseX, _phaseY) = (x, y);
        _cols = _rows = -1;
        Fill();
    }

    /// <summary>Tiles the full width and height of the layer seamlessly; appends new rows incrementally as long pages grow.</summary>
    private void Fill()
    {
        if (Visibility != Visibility.Visible) return;
        var w = Math.Max(ActualWidth, _coveredWidth);
        var h = Math.Max(ActualHeight, _coveredHeight);
        if (w <= 0 || h <= 0) return;
        _coveredWidth = w;
        _coveredHeight = h;
        var extraX = _phaseX > 0 ? 1 : 0;
        var extraY = _phaseY > 0 ? 1 : 0;
        var cols = (int)Math.Ceiling(w / Tile) + extraX;
        var rows = (int)Math.Ceiling(h / Tile) + extraY;
        if (cols == _cols && rows == _rows && Children.Count == cols * rows) return;

        var bmp = Bitmap(Helpers.ThemeResolver.IsEffectiveDark(this));
        if (_cols == cols && rows > _rows && Children.Count == cols * _rows)
        {
            for (var y = _rows; y < rows; y++)
                for (var x = 0; x < cols; x++)
                    AddTile(bmp, x, y);
            _rows = rows;
            return;
        }

        _cols = cols;
        _rows = rows;
        Children.Clear();
        for (var y = 0; y < rows; y++)
            for (var x = 0; x < cols; x++)
                AddTile(bmp, x, y);
    }

    private void AddTile(WriteableBitmap bmp, int x, int y)
    {
        var img = new Image { Source = bmp, Width = Tile, Height = Tile, Stretch = Stretch.None, IsHitTestVisible = false };
        SetLeft(img, x * Tile - _phaseX);
        SetTop(img, y * Tile - _phaseY);
        Children.Add(img);
    }
}
