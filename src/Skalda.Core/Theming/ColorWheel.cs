namespace Skalda.Core.Theming;

/// <summary>Geometry of the color disc in the theme editor: hue is the angle, chroma the distance from the center.</summary>
public static class ColorWheel
{
    /// <summary>Chroma at the rim of the disc.</summary>
    public const double MaxChroma = 0.30;
    /// <summary>Lightness the disc is drawn at (and the color of a freshly placed point).</summary>
    public const double ReferenceLightness = 0.72;

    /// <summary>The color under a point of the unit disc (x right, y down, both -1..1). Points outside the rim are clamped to it.</summary>
    public static Rgb ColorAt(double x, double y, double lightness = ReferenceLightness)
    {
        var r = Math.Min(1, Math.Sqrt(x * x + y * y));
        var hue = r < 1e-9 ? 0 : ColorSpace.NormalizeHue(Math.Atan2(-y, x) * 180 / Math.PI);
        return ColorSpace.ToRgb(new Oklch(lightness, r * MaxChroma, hue));
    }

    /// <summary>Where a color sits on the disc (unit coordinates, clamped to the rim).</summary>
    public static (double X, double Y) PositionOf(Rgb color)
    {
        var lch = ColorSpace.ToOklch(color);
        var r = Math.Min(1, lch.C / MaxChroma);
        var rad = lch.H * Math.PI / 180;
        return (r * Math.Cos(rad), -r * Math.Sin(rad));
    }

    /// <summary>The disc as <paramref name="size"/>×<paramref name="size"/> BGRA pixels (premultiplied, transparent outside, 1 px soft rim).</summary>
    public static byte[] Render(int size, double lightness = ReferenceLightness)
    {
        var pixels = new byte[size * size * 4];
        var radius = size / 2.0;
        for (var py = 0; py < size; py++)
            for (var px = 0; px < size; px++)
            {
                var x = (px + 0.5 - radius) / radius;
                var y = (py + 0.5 - radius) / radius;
                var d = Math.Sqrt(x * x + y * y);
                var coverage = Math.Clamp((1 - d) * radius + 0.5, 0, 1);
                if (coverage <= 0) continue;
                var c = ColorAt(x, y, lightness);
                var i = (py * size + px) * 4;
                pixels[i] = (byte)(c.B * coverage);
                pixels[i + 1] = (byte)(c.G * coverage);
                pixels[i + 2] = (byte)(c.R * coverage);
                pixels[i + 3] = (byte)(255 * coverage);
            }
        return pixels;
    }
}

/// <summary>Procedural 1×1 px monochrome micro-grain tile for the theme background (high-frequency, zero blotches).</summary>
public static class Grain
{
    /// <summary>
    /// A <paramref name="size"/>×<paramref name="size"/> BGRA (premultiplied) monochrome 1×1 px micro-grain tile.
    /// <paramref name="amount"/> is 0..0.15: 0 gives a fully transparent tile. Deterministic for a given seed.
    /// </summary>
    public static byte[] Create(int size, double amount, int seed = 1)
    {
        amount = double.IsFinite(amount) ? Math.Clamp(amount, 0, ThemeSpec.MaxGrain) : 0;
        var pixels = new byte[size * size * 4];
        if (amount <= 0 || size <= 0) return pixels;

        var total = size * size;
        var raw = new double[total];
        var state = (uint)seed * 2654435761u + 1;
        for (var i = 0; i < total; i++)
        {
            state = Next(state);
            raw[i] = ((state >> 8) & 0xFFFF) / 65535.0 - 0.5;
        }

        for (var y = 0; y < size; y++)
        {
            var yn = ((y - 1 + size) % size) * size;
            var yc = y * size;
            var ys = ((y + 1) % size) * size;
            for (var x = 0; x < size; x++)
            {
                var xw = (x - 1 + size) % size;
                var xe = (x + 1) % size;
                var hp = raw[yc + x] - 0.45 * 0.25 * (raw[yn + x] + raw[ys + x] + raw[yc + xw] + raw[yc + xe]);
                var light = hp >= 0;
                var mag = Math.Clamp(Math.Abs(hp) * 2.0, 0.0, 1.0);
                var alpha = (byte)Math.Min(255, Math.Round(amount * 2.0 * 255.0 * mag));
                var p = light ? alpha : (byte)0;
                var idx = (yc + x) * 4;
                pixels[idx] = p;
                pixels[idx + 1] = p;
                pixels[idx + 2] = p;
                pixels[idx + 3] = alpha;
            }
        }
        return pixels;
    }

    private static uint Next(uint s)
    {
        s ^= s << 13;
        s ^= s >> 17;
        s ^= s << 5;
        return s;
    }
}
