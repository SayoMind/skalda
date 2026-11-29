namespace Skalda.Core.Theming;

/// <summary>
/// Procedural page covers (no third-party images): dots, stripes, grid, waves, checks and rings in soft colors that read well
/// under the black or white page title. <see cref="Render"/> returns BGRA pixels (premultiplied alpha is not needed: opaque).
/// </summary>
public static class CoverPattern
{
    public static readonly IReadOnlyList<string> Names = ["dots", "stripes", "grid", "waves", "checks", "rings"];

    private static readonly Dictionary<string, (Rgb Back, Rgb Ink)> Colors = new()
    {
        ["dots"] = (Rgb.Parse("#F3EDE3"), Rgb.Parse("#D2BFA3")),
        ["stripes"] = (Rgb.Parse("#DDEBF1"), Rgb.Parse("#B9D5E3")),
        ["grid"] = (Rgb.Parse("#EEEAF6"), Rgb.Parse("#C9BDE2")),
        ["waves"] = (Rgb.Parse("#DDEDEA"), Rgb.Parse("#A9D2C8")),
        ["checks"] = (Rgb.Parse("#FBE4D3"), Rgb.Parse("#F2C5A2")),
        ["rings"] = (Rgb.Parse("#FBF3DB"), Rgb.Parse("#E8D49A")),
    };

    public static bool IsKnown(string name) => Colors.ContainsKey(name);

    /// <summary>Opaque BGRA pixels of the pattern (width × height × 4 bytes).</summary>
    public static byte[] Render(string name, int width, int height)
    {
        if (!Colors.TryGetValue(name, out var c)) throw new ArgumentException($"Unknown cover pattern '{name}'.", nameof(name));
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        var px = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var t = Coverage(name, x, y, width, height); // 0 = background, 1 = ink (anti-aliased in between)
                var i = (y * width + x) * 4;
                px[i] = Mix(c.Back.B, c.Ink.B, t);
                px[i + 1] = Mix(c.Back.G, c.Ink.G, t);
                px[i + 2] = Mix(c.Back.R, c.Ink.R, t);
                px[i + 3] = 255;
            }
        return px;
    }

    private static byte Mix(byte a, byte b, double t) => (byte)Math.Round(a + (b - a) * Math.Clamp(t, 0, 1));

    private static double Smooth(double distance, double edge) => Math.Clamp(edge - distance + 0.5, 0, 1);

    private static double Coverage(string name, int x, int y, int w, int h)
    {
        switch (name)
        {
            case "dots":
            {
                const int cell = 28;
                var row = y / cell;
                var cx = (x + (row % 2) * cell / 2) % cell - cell / 2.0;
                var cy = y % cell - cell / 2.0;
                return Smooth(Math.Sqrt(cx * cx + cy * cy), 4.5);
            }
            case "stripes":
            {
                var d = ((x + y) % 36 + 36) % 36;
                return d < 14 ? 1 : d < 15 ? 15 - d : 0;
            }
            case "grid":
            {
                var gx = Math.Min(x % 32, 32 - x % 32);
                var gy = Math.Min(y % 32, 32 - y % 32);
                return Smooth(Math.Min(gx, gy), 1.0);
            }
            case "waves":
            {
                var phase = Math.Sin(x / 46.0 * Math.PI) * 9;
                var d = Math.Abs(((y + phase) % 30 + 30) % 30 - 15);
                return Smooth(d, 3.5);
            }
            case "checks":
            {
                const int cell = 40;
                return ((x / cell) + (y / cell)) % 2 == 0 ? 1 : 0;
            }
            default: // rings around a point to the right of the title
            {
                var dx = x - w * 0.78;
                var dy = y - h * 0.55;
                var r = Math.Sqrt(dx * dx + dy * dy);
                var d = Math.Abs(r % 26 - 13);
                return Smooth(d, 3.0);
            }
        }
    }
}
