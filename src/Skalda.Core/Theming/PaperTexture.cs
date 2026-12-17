namespace Skalda.Core.Theming;

/// <summary>
/// High-frequency, fine-grained 1×1 px monochrome micro-grain tile (zero low-frequency blotches, zero blur, zero worm-like fibres).
/// Uses a wrap-around spatial high-pass filter over deterministic uniform white noise so adjacent pixels never clump into dirty patches
/// and tile boundaries meet with zero visible periodicity seams. Rendered at 1.5–3% final layer opacity when explicitly enabled.
/// </summary>
public static class PaperTexture
{
    public const int DefaultSize = 256;

    public static byte[] CreateAlpha(int size = DefaultSize, int seed = 11)
    {
        if (size < 16 || (size & (size - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(size), "The tile size is a power of two (16 or more).");

        var total = size * size;
        var raw = new double[total];
        var state = (uint)seed * 2654435761u + 0x9E3779B9u;
        for (var i = 0; i < total; i++)
        {
            state = Next(state);
            var u1 = ((state >> 8) & 0xFFFF) / 65535.0;
            state = Next(state);
            var u2 = ((state >> 8) & 0xFFFF) / 65535.0;
            // Triangular zero-mean 1×1 px noise in [-0.5, +0.5]
            raw[i] = (u1 + u2) * 0.5 - 0.5;
        }

        // Wrap-around high-pass filter (blue-noise approximation): suppresses any accidental low-frequency clumps
        // while keeping strictly 1×1 px monochrome crispness and exact toroidal tile continuity.
        var mask = size - 1;
        var result = new byte[total];
        for (var y = 0; y < size; y++)
        {
            var yn = ((y - 1) & mask) * size;
            var yc = y * size;
            var ys = ((y + 1) & mask) * size;
            for (var x = 0; x < size; x++)
            {
                var xw = (x - 1) & mask;
                var xe = (x + 1) & mask;
                var center = raw[yc + x];
                var ring = (
                    raw[yn + x] + raw[ys + x] + raw[yc + xw] + raw[yc + xe] +
                    0.5 * (raw[yn + xw] + raw[yn + xe] + raw[ys + xw] + raw[ys + xe])) / 6.0;
                var highPass = center - 0.55 * ring;
                var alpha = (int)Math.Round(128.0 + highPass * 220.0);
                result[yc + x] = (byte)Math.Clamp(alpha, 0, 255);
            }
        }
        return result;
    }

    private static uint Next(uint s)
    {
        s ^= s << 13;
        s ^= s >> 17;
        s ^= s << 5;
        return s;
    }
}
