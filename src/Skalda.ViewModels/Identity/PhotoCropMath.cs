namespace Skalda.ViewModels.Identity;

/// <summary>A square region of the source image, in source pixels.</summary>
public readonly record struct CropRect(double X, double Y, double Size);

/// <summary>
/// The arithmetic of the round photo crop: the image always covers the square viewport (zoom 1 = the short side fits),
/// the user zooms (1–4×) and drags; the offset is clamped so no empty space can enter the circle. The result is the
/// square of the source image under the viewport, which the view scales to 256×256 and 64×64.
/// </summary>
public static class PhotoCropMath
{
    public const double MinZoom = 1, MaxZoom = 4;

    /// <summary>Scale (viewport DIPs per source pixel) at zoom 1: the short side of the image fills the viewport.</summary>
    public static double BaseScale(double width, double height, double viewport) => viewport / Math.Min(width, height);

    public static double Scale(double width, double height, double viewport, double zoom) =>
        BaseScale(width, height, viewport) * Math.Clamp(zoom, MinZoom, MaxZoom);

    /// <summary>The offset (from the centred position, in DIPs) limited so the image still covers the viewport.</summary>
    public static (double X, double Y) ClampOffset(double width, double height, double viewport, double zoom, double offsetX, double offsetY)
    {
        var s = Scale(width, height, viewport, zoom);
        var maxX = Math.Max(0, (width * s - viewport) / 2);
        var maxY = Math.Max(0, (height * s - viewport) / 2);
        return (Math.Clamp(offsetX, -maxX, maxX), Math.Clamp(offsetY, -maxY, maxY));
    }

    /// <summary>Where the image's top-left corner sits in the viewport (DIPs) for a zoom and offset.</summary>
    public static (double Left, double Top, double Width, double Height) Placement(double width, double height, double viewport, double zoom, double offsetX, double offsetY)
    {
        var s = Scale(width, height, viewport, zoom);
        var (ox, oy) = ClampOffset(width, height, viewport, zoom, offsetX, offsetY);
        return ((viewport - width * s) / 2 + ox, (viewport - height * s) / 2 + oy, width * s, height * s);
    }

    /// <summary>The square of the source image under the viewport.</summary>
    public static CropRect Source(double width, double height, double viewport, double zoom, double offsetX, double offsetY)
    {
        var s = Scale(width, height, viewport, zoom);
        var (left, top, _, _) = Placement(width, height, viewport, zoom, offsetX, offsetY);
        var size = viewport / s;
        var x = Math.Clamp(-left / s, 0, Math.Max(0, width - size));
        var y = Math.Clamp(-top / s, 0, Math.Max(0, height - size));
        return new CropRect(x, y, Math.Min(size, Math.Min(width, height)));
    }
}
