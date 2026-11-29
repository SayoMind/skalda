using Skalda.Core.Theming;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;

namespace Skalda.UI.WinUI.Helpers;

/// <summary>
/// Paints a page's cover from one layout (<see cref="CoverGeometry"/>), for the page's top area and for its tab alike, so the active
/// tab and the cover under it are one surface: the same gradient line, the same picture at the same place and scale.
/// </summary>
public static class CoverPaint
{
    public enum Kind { None, Color, Gradient, Picture }

    /// <summary>What kind of paint a cover value needs (an uploaded picture or a procedural pattern is a picture).</summary>
    public static Kind KindOf(string? cover, string? imagePath)
    {
        if (imagePath is not null && File.Exists(imagePath)) return Kind.Picture;
        if (cover is null) return Kind.None;
        if (cover.StartsWith("pattern:", StringComparison.Ordinal) && CoverPattern.IsKnown(cover[8..])) return Kind.Picture;
        if (cover.StartsWith("gradient:", StringComparison.Ordinal)) return Kind.Gradient;
        return cover.StartsWith("asset:", StringComparison.Ordinal) ? Kind.None : Kind.Color;
    }

    private const int MaxBitmapCache = 24;
    private static readonly object BitmapCacheLock = new();
    private static readonly Dictionary<(string Path, int DecodeWidth, long Ticks), LinkedListNode<(string Path, int DecodeWidth, long Ticks, BitmapImage Image)>> BitmapCache = new();
    private static readonly LinkedList<(string Path, int DecodeWidth, long Ticks, BitmapImage Image)> BitmapLru = new();

    /// <summary>The picture of an image or pattern cover (a pattern's shared rendering; an LRU-cached bitmap for an uploaded picture).</summary>
    public static ImageSource? PictureSource(string? cover, string? imagePath, int decodeWidth = 0)
    {
        if (imagePath is not null && File.Exists(imagePath))
        {
            long ticks = 0;
            try { ticks = File.GetLastWriteTimeUtc(imagePath).Ticks; } catch (IOException) { }
            var key = (imagePath, decodeWidth, ticks);
            lock (BitmapCacheLock)
            {
                if (BitmapCache.TryGetValue(key, out var node))
                {
                    BitmapLru.Remove(node);
                    BitmapLru.AddFirst(node);
                    return node.Value.Image;
                }
            }
            var bmp = new BitmapImage();
            if (decodeWidth > 0) { bmp.DecodePixelWidth = decodeWidth; bmp.DecodePixelType = DecodePixelType.Logical; }
            bmp.UriSource = new Uri(imagePath);
            lock (BitmapCacheLock)
            {
                if (!BitmapCache.ContainsKey(key))
                {
                    var node = BitmapLru.AddFirst((imagePath, decodeWidth, ticks, bmp));
                    BitmapCache[key] = node;
                    while (BitmapCache.Count > MaxBitmapCache && BitmapLru.Last is { } oldest)
                    {
                        BitmapLru.RemoveLast();
                        BitmapCache.Remove((oldest.Value.Path, oldest.Value.DecodeWidth, oldest.Value.Ticks));
                    }
                }
            }
            return bmp;
        }
        return cover is not null && cover.StartsWith("pattern:", StringComparison.Ordinal) && Bind.PatternBrush(cover[8..]) is ImageBrush { ImageSource: { } src } ? src : null;
    }

    /// <summary>The pixel size of a picture source (0 × 0 until a bitmap has opened).</summary>
    public static (double W, double H) PixelSize(ImageSource? source) => source switch
    {
        BitmapImage b => (b.PixelWidth, b.PixelHeight),
        WriteableBitmap w => (w.PixelWidth, w.PixelHeight),
        _ => (0, 0),
    };

    /// <summary>
    /// The cover gradient as an absolute-mapped brush for an element whose top-left lies at <paramref name="origin"/> in page coordinates
    /// (the page's cover area: (0, 0); a tab: its position above the page).
    /// </summary>
    public static LinearGradientBrush Gradient(string cover, double width, double height, (double X, double Y) origin)
    {
        var n = int.TryParse(cover.AsSpan(9), out var k) ? k : 0;
        var (a, b) = CoverGradients.Get(n);
        var brush = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute };
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, a.R, a.G, a.B), Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, b.R, b.G, b.B), Offset = 1 });
        MoveGradient(brush, width, height, origin);
        return brush;
    }

    /// <summary>Re-anchors an absolute gradient for a new cover size or element position.</summary>
    public static void MoveGradient(LinearGradientBrush brush, double width, double height, (double X, double Y) origin)
    {
        var (x0, y0, x1, y1) = CoverGeometry.GradientLine(width, height, CoverGeometry.TabReach);
        brush.StartPoint = new Windows.Foundation.Point(x0 - origin.X, y0 - origin.Y);
        brush.EndPoint = new Windows.Foundation.Point(x1 - origin.X, y1 - origin.Y);
    }

    /// <summary>The picture's rectangle in the coordinates of an element at <paramref name="origin"/> (page coordinates).</summary>
    public static Box PictureRect(double width, double height, (double W, double H) picture, double offset, (double X, double Y) origin) =>
        CoverGeometry.Into(CoverGeometry.ImageRect(width, height, CoverGeometry.TabReach, picture.W, picture.H, offset), origin);

    /// <summary>
    /// Places a picture brush (Stretch = Fill) so that inside an element of <paramref name="elementWidth"/> × <paramref name="elementHeight"/>
    /// the picture covers <paramref name="rect"/> (element coordinates): Fill maps it onto the element, the transform then scales and
    /// moves it there.
    /// </summary>
    public static void PlacePicture(ImageBrush brush, Box rect, double elementWidth, double elementHeight)
    {
        brush.Stretch = Stretch.Fill;
        if (elementWidth <= 0 || elementHeight <= 0 || rect.Width <= 0 || rect.Height <= 0) return;
        brush.Transform = new CompositeTransform
        {
            ScaleX = rect.Width / elementWidth,
            ScaleY = rect.Height / elementHeight,
            TranslateX = rect.X,
            TranslateY = rect.Y,
        };
    }
}
