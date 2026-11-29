using Skalda.Core.Theming;

namespace Skalda.Core.Tests.Theming;

/// <summary>The procedural paper tile: seamless, soft, deterministic.</summary>
public class PaperTextureTests
{
    [Fact]
    public void TheTile_IsSeamless_EdgesContinueEachOther()
    {
        const int n = 256;
        var a = PaperTexture.CreateAlpha(n);
        double Diff(Func<int, (int, int)> pair)
        {
            double sum = 0;
            for (var i = 0; i < n; i++) { var (p, q) = pair(i); sum += Math.Abs(a[p] - a[q]); }
            return sum / n;
        }
        // the jump across the wrap (last column → first column) is no larger than an ordinary step inside the tile
        var wrapX = Diff(i => (i * n + n - 1, i * n));
        var insideX = Diff(i => (i * n + 100, i * n + 101));
        var wrapY = Diff(i => ((n - 1) * n + i, i));
        var insideY = Diff(i => (100 * n + i, 101 * n + i));
        Assert.True(wrapX < insideX * 1.6 + 2, $"horizontal seam {wrapX:0.0} vs {insideX:0.0}");
        Assert.True(wrapY < insideY * 1.6 + 2, $"vertical seam {wrapY:0.0} vs {insideY:0.0}");
    }

    [Fact]
    public void TheTile_IsSoft_NotHarshNoise_AndDeterministic()
    {
        var a = PaperTexture.CreateAlpha();
        var mean = a.Average(b => (double)b);
        var spread = Math.Sqrt(a.Average(b => (b - mean) * (b - mean)));
        Assert.InRange(mean, 80, 160);
        Assert.InRange(spread, 10, 60);
        Assert.Equal(a, PaperTexture.CreateAlpha());
        Assert.NotEqual(a, PaperTexture.CreateAlpha(seed: 12));
        Assert.Throws<ArgumentOutOfRangeException>(() => PaperTexture.CreateAlpha(100));
    }
}
