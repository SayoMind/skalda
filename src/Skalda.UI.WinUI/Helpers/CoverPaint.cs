using Skalda.Core.Theming;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Skalda.UI.WinUI.Helpers;

/// <summary>
/// Paints a page's cover from one layout (<see cref="CoverGeometry"/>), for the page's top area and for its tab alike, so the active
/// tab and the cover under it are one surface: the same picture at the exact same place and scale.
/// </summary>
public static class CoverPaint
{
    // Share the same tint across the artwork, its tab, the scoops and swatches.
    public static SolidColorBrush? Night(string? value, bool dark)
    {
        if (!dark || string.IsNullOrEmpty(value)) return null;
        var alpha = value.StartsWith("asset:", StringComparison.Ordinal) ? 158 :
            (int)Math.Clamp(48 + Math.Sqrt(CoverToneAnalyzer.ForValue(value)?.High ?? 0.4) * 144, 58, 174);
        return new SolidColorBrush(Windows.UI.Color.FromArgb((byte)alpha, 13, 16, 23));
    }

    public enum Kind { None, Color, Picture }

    /// <summary>What kind of paint a cover value needs (uploaded images and Concept A procedural art covers are pictures).</summary>
    public static Kind KindOf(string? cover, string? imagePath)
    {
        if (imagePath is not null && File.Exists(imagePath)) return Kind.Picture;
        if (string.IsNullOrWhiteSpace(cover)) return Kind.None;
        if (ConceptACovers.ResolveOrFallback(cover) is not null) return Kind.Picture;
        return cover.StartsWith("asset:", StringComparison.Ordinal) ? Kind.None : Kind.Color;
    }

    private const int MaxBitmapCache = 8;
    private static readonly object BitmapCacheLock = new();
    private static readonly Dictionary<(string Path, int DecodeWidth, long Ticks), LinkedListNode<(string Path, int DecodeWidth, long Ticks, BitmapImage Image)>> BitmapCache = new();
    private static readonly LinkedList<(string Path, int DecodeWidth, long Ticks, BitmapImage Image)> BitmapLru = new();

    /// <summary>The picture of an uploaded image or Concept A procedural art cover.</summary>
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
            if (decodeWidth > 0) { bmp.DecodePixelWidth = decodeWidth; bmp.DecodePixelType = DecodePixelType.Physical; }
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
        if (cover is not null && ConceptACovers.ResolveOrFallback(cover) is { } def
            && Bind.ConceptACoverBrush(def.Id, thumbnail: false) is ImageBrush { ImageSource: { } src })
            return src;
        return null;
    }

    /// <summary>The pixel size of a picture source (0 × 0 until a bitmap has opened).</summary>
    public static (double W, double H) PixelSize(ImageSource? source) => source switch
    {
        BitmapImage b => (b.PixelWidth, b.PixelHeight),
        WriteableBitmap w => (w.PixelWidth, w.PixelHeight),
        _ => (0, 0),
    };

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
