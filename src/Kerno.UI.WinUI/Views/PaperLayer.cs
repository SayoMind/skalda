using System.Runtime.InteropServices.WindowsRuntime;
using Kerno.Core.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Kerno.UI.WinUI.Views;

/// <summary>
/// The paper texture of the page: one procedural 256×256 tile (<see cref="PaperTexture"/>), drawn once per theme as dark
/// ink (light theme) or light ink (dark theme), repeated by a grid of images that share the bitmap (the GPU keeps one
/// texture). Faint: 3 % in the light theme, 2 % in the dark theme. Never takes input. Shown only when the person keeps
/// "Paper effect on the page" on.
/// </summary>
public sealed partial class PaperLayer : Canvas
{
    private const int Tile = PaperTexture.DefaultSize;
    public const double LightOpacity = 0.03, DarkOpacity = 0.02;
    private static WriteableBitmap? _light, _dark;
    private int _cols, _rows;

    public PaperLayer()
    {
        IsHitTestVisible = false;
        SizeChanged += (_, e) =>
        {
            Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
            Fill();
        };
        ActualThemeChanged += (_, _) => ApplyTheme();
        Loaded += (_, _) => ApplyTheme();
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
        var dark = ActualTheme == ElementTheme.Dark;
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

    /// <summary>Enough tiles to cover the layer (a 4K page needs about 15×9).</summary>
    private void Fill()
    {
        if (Visibility != Visibility.Visible || ActualWidth <= 0 || ActualHeight <= 0) return;
        var extra = _phaseX > 0 || _phaseY > 0 ? 1 : 0;
        var cols = (int)Math.Ceiling(ActualWidth / Tile) + extra;
        var rows = (int)Math.Ceiling(ActualHeight / Tile) + extra;
        if (cols == _cols && rows == _rows) return;
        _cols = cols;
        _rows = rows;
        Children.Clear();
        var bmp = Bitmap(ActualTheme == ElementTheme.Dark);
        for (var y = 0; y < rows; y++)
            for (var x = 0; x < cols; x++)
            {
                var img = new Image { Source = bmp, Width = Tile, Height = Tile, Stretch = Stretch.None, IsHitTestVisible = false };
                SetLeft(img, x * Tile - _phaseX);
                SetTop(img, y * Tile - _phaseY);
                Children.Add(img);
            }
    }
}
