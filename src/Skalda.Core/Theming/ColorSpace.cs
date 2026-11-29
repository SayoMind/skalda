using System.Globalization;

namespace Skalda.Core.Theming;

/// <summary>An sRGB color, 8 bits per channel.</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    public string Hex => $"#{R:X2}{G:X2}{B:X2}";

    /// <summary>Parses <c>#RGB</c>, <c>#RRGGBB</c> (the <c>#</c> is optional). Returns false for anything else.</summary>
    public static bool TryParse(string? text, out Rgb color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim().TrimStart('#');
        if (s.Length == 3) s = string.Concat(s.Select(c => new string(c, 2)));
        if (s.Length != 6 || !s.All(Uri.IsHexDigit)) return false;
        color = new Rgb(
            byte.Parse(s.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            byte.Parse(s.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            byte.Parse(s.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
        return true;
    }

    public static Rgb Parse(string text) => TryParse(text, out var c) ? c : throw new FormatException($"Not a hex color: '{text}'");
}

/// <summary>A color in OKLCH: perceptual lightness <c>L</c> 0..1, chroma <c>C</c> (about 0..0.37), hue <c>H</c> in degrees 0..360.</summary>
public readonly record struct Oklch(double L, double C, double H);

/// <summary>sRGB ⇄ OKLab ⇄ OKLCH (Björn Ottosson's matrices) with gamut mapping by chroma reduction (hue and lightness are kept).</summary>
public static class ColorSpace
{
    public static double SrgbToLinear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

    public static double LinearToSrgb(double c) => c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055;

    public static Oklch ToOklch(Rgb c)
    {
        var (l, a, b) = ToOklab(SrgbToLinear(c.R / 255.0), SrgbToLinear(c.G / 255.0), SrgbToLinear(c.B / 255.0));
        var chroma = Math.Sqrt(a * a + b * b);
        var hue = chroma < 1e-4 ? 0 : NormalizeHue(Math.Atan2(b, a) * 180 / Math.PI);
        return new Oklch(l, chroma < 1e-4 ? 0 : chroma, hue);
    }

    /// <summary>Converts to sRGB. A color outside the sRGB gamut keeps its lightness and hue and loses chroma until it fits.</summary>
    public static Rgb ToRgb(Oklch c)
    {
        var l = Math.Clamp(c.L, 0, 1);
        var chroma = Math.Max(0, c.C);
        if (!TryLinear(l, chroma, c.H, out var lin))
        {
            double lo = 0, hi = chroma;
            for (var i = 0; i < 24; i++)
            {
                var mid = (lo + hi) / 2;
                if (TryLinear(l, mid, c.H, out _)) lo = mid; else hi = mid;
            }
            TryLinear(l, lo, c.H, out lin);
        }
        return new Rgb(Quantize(lin.R), Quantize(lin.G), Quantize(lin.B));
    }

    /// <summary>The largest chroma that stays inside sRGB at this lightness and hue.</summary>
    public static double MaxChroma(double l, double hue)
    {
        if (TryLinear(l, 0.4, hue, out _)) return 0.4;
        double lo = 0, hi = 0.4;
        for (var i = 0; i < 24; i++)
        {
            var mid = (lo + hi) / 2;
            if (TryLinear(l, mid, hue, out _)) lo = mid; else hi = mid;
        }
        return lo;
    }

    public static double NormalizeHue(double h)
    {
        h %= 360;
        return h < 0 ? h + 360 : h;
    }

    /// <summary>Smallest signed difference between two hues, in degrees (-180..180].</summary>
    public static double HueDelta(double a, double b)
    {
        var d = NormalizeHue(a - b);
        return d > 180 ? d - 360 : d;
    }

    /// <summary>Interpolates in OKLab (not in sRGB), so a gradient between two hues does not pass through a gray or muddy middle.</summary>
    public static Rgb Mix(Rgb from, Rgb to, double t)
    {
        t = Math.Clamp(t, 0, 1);
        var a = ToLab(from);
        var b = ToLab(to);
        var (r, g, bl) = FromOklab(a.L + (b.L - a.L) * t, a.A + (b.A - a.A) * t, a.B + (b.B - a.B) * t);
        return new Rgb(Quantize(r), Quantize(g), Quantize(bl));
    }

    // ------------------------------------------------------------------ internals

    private static (double L, double A, double B) ToLab(Rgb c) =>
        ToOklab(SrgbToLinear(c.R / 255.0), SrgbToLinear(c.G / 255.0), SrgbToLinear(c.B / 255.0));

    private static (double L, double A, double B) ToOklab(double r, double g, double b)
    {
        var l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        var m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        var s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        return (0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s,
                1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
                0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
    }

    private static (double R, double G, double B) FromOklab(double l, double a, double b)
    {
        var l_ = l + 0.3963377774 * a + 0.2158037573 * b;
        var m_ = l - 0.1055613458 * a - 0.0638541728 * b;
        var s_ = l - 0.0894841775 * a - 1.2914855480 * b;
        double lc = l_ * l_ * l_, mc = m_ * m_ * m_, sc = s_ * s_ * s_;
        return (4.0767416621 * lc - 3.3077115913 * mc + 0.2309699292 * sc,
                -1.2684380046 * lc + 2.6097574011 * mc - 0.3413193965 * sc,
                -0.0041960863 * lc - 0.7034186147 * mc + 1.7076147010 * sc);
    }

    private static bool TryLinear(double l, double chroma, double hue, out (double R, double G, double B) rgb)
    {
        var h = hue * Math.PI / 180;
        rgb = FromOklab(l, chroma * Math.Cos(h), chroma * Math.Sin(h));
        const double eps = 1e-5;
        return rgb.R is >= -eps and <= 1 + eps && rgb.G is >= -eps and <= 1 + eps && rgb.B is >= -eps and <= 1 + eps;
    }

    private static byte Quantize(double linear) =>
        (byte)Math.Clamp((int)Math.Round(LinearToSrgb(Math.Clamp(linear, 0, 1)) * 255), 0, 255);
}
