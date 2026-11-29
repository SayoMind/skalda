namespace Skalda.Core.Theming;

/// <summary>
/// A seamless paper tile drawn from scratch (no image files): soft periodic value noise for the pulp, a fine micro-grain,
/// and a few hundred short, slightly curved fibres that wrap around the edges. The result is an alpha map 0..255 — the
/// view paints it as dark ink on a light page or light ink on a dark page, at 1.5–4 % opacity, so it reads as the texture
/// of thick paper rather than digital noise. Deterministic for a given seed.
/// </summary>
public static class PaperTexture
{
    public const int DefaultSize = 256;

    public static byte[] CreateAlpha(int size = DefaultSize, int seed = 11)
    {
        if (size < 16 || (size & (size - 1)) != 0) throw new ArgumentOutOfRangeException(nameof(size), "The tile size is a power of two (16 or more).");
        var rnd = new Random(seed);
        var field = new double[size * size];

        // pulp: three octaves of periodic value noise (cells divide the tile, so the edges meet)
        foreach (var (cells, weight) in new[] { (16, 0.18), (32, 0.22), (64, 0.25) })
        {
            var lattice = new double[cells * cells];
            for (var i = 0; i < lattice.Length; i++) lattice[i] = rnd.NextDouble();
            var step = (double)size / cells;
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    double gx = x / step, gy = y / step;
                    int x0 = (int)gx, y0 = (int)gy;
                    double fx = Smooth(gx - x0), fy = Smooth(gy - y0);
                    int x1 = (x0 + 1) % cells, y1 = (y0 + 1) % cells;
                    x0 %= cells; y0 %= cells;
                    var top = Lerp(lattice[y0 * cells + x0], lattice[y0 * cells + x1], fx);
                    var bottom = Lerp(lattice[y1 * cells + x0], lattice[y1 * cells + x1], fx);
                    field[y * size + x] += weight * Lerp(top, bottom, fy);
                }
        }
        // centre the pulp around zero and keep it soft
        var mean = field.Average();
        for (var i = 0; i < field.Length; i++) field[i] = (field[i] - mean) * 0.9;

        // micro-grain, softened by a wrap-around 3×3 blur so it reads as paper tooth, not pixel noise
        var grain = new double[field.Length];
        for (var i = 0; i < grain.Length; i++) grain[i] = rnd.NextDouble() - 0.5;
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                double sum = 0;
                for (var dy = -1; dy <= 1; dy++)
                    for (var dx = -1; dx <= 1; dx++)
                        sum += grain[((y + dy + size) % size) * size + (x + dx + size) % size];
                field[y * size + x] += sum / 9 * 0.35;
            }

        // fibres: short arcs, drawn with wrap-around so the tile stays seamless
        var fibres = size * size / 220;
        for (var f = 0; f < fibres; f++)
        {
            double x = rnd.NextDouble() * size, y = rnd.NextDouble() * size;
            var angle = rnd.NextDouble() * Math.PI * 2;
            var bend = (rnd.NextDouble() - 0.5) * 0.12;
            var length = 6 + rnd.NextDouble() * 22;
            var strength = 0.08 + rnd.NextDouble() * 0.14;
            for (var t = 0.0; t < length; t += 0.5)
            {
                var px = ((int)Math.Floor(x) % size + size) % size;
                var py = ((int)Math.Floor(y) % size + size) % size;
                // fade in and out along the fibre
                var envelope = Math.Sin(Math.PI * t / length);
                field[py * size + px] += strength * envelope;
                angle += bend;
                x += Math.Cos(angle) * 0.5;
                y += Math.Sin(angle) * 0.5;
            }
        }

        // map to 0..255 around a mid level; the view's opacity keeps it faint
        var result = new byte[size * size];
        for (var i = 0; i < field.Length; i++)
            result[i] = (byte)Math.Clamp((int)Math.Round(110 + field[i] * 170), 0, 255);
        return result;
    }

    private static double Smooth(double t) => t * t * (3 - 2 * t);
    private static double Lerp(double a, double b, double t) => a + (b - a) * t;
}
