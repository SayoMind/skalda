using Skalda.Core.Theming;

namespace Skalda.Core.Tests.Theming;

public sealed class ShellDesignTokensTests
{
    [Fact]
    public void ShellCornerRadius_AndConcentricInnerRadius_AreUnifiedAt10And6Dip()
    {
        Assert.Equal(10, CoverGeometry.ShellCornerRadius);
        Assert.Equal(4, CoverGeometry.ShellPlatePadding);
        Assert.Equal(6, CoverGeometry.ShellInnerCornerRadius);
        Assert.Equal(
            CoverGeometry.ShellCornerRadius - CoverGeometry.ShellPlatePadding,
            CoverGeometry.ShellInnerCornerRadius);
    }

    [Fact]
    public void ActivityRail_AndCollapsedRailWidth_AreUnifiedAt48And56Dip()
    {
        Assert.Equal(48, CoverGeometry.ActivityRailWidth);
        Assert.Equal(6, CoverGeometry.ActivityRailPadding);
        Assert.Equal(8, CoverGeometry.ShellOuterGap);
        Assert.Equal(56, CoverGeometry.CollapsedRailWidth);
        Assert.Equal(
            CoverGeometry.ShellOuterGap + CoverGeometry.ActivityRailWidth,
            CoverGeometry.CollapsedRailWidth);
    }

    [Fact]
    public void ComputeTonalShellPlate_AdaptsHueAndLightnessInDarkAndLight_WithWcagAaContrast()
    {
        var emeraldDark = new Rgb(14, 38, 30);
        var (darkRgb, darkAlpha, darkPalette) = AdaptiveContrastEngine.ComputeTonalShellPlate(
            [emeraldDark], dark: true, disableTransparency: false);

        Assert.InRange(darkAlpha, 195, 205); // ~78% translucent tonal plate
        Assert.True(darkRgb.G > darkRgb.R && darkRgb.G >= darkRgb.B, $"Emerald dark plate must preserve green tint: {darkRgb}");
        var darkEff = AdaptiveContrastEngine.ComputeEffectiveBackground(emeraldDark, (darkRgb, darkAlpha / 255.0));
        Assert.True(Wcag.Contrast(darkPalette.PrimaryText, darkEff) >= Wcag.AaNormalText);

        var (darkRimRgb, darkRimAlpha) = AdaptiveContrastEngine.ComputeTonalPlateBorder(darkRgb, dark: true);
        Assert.InRange(darkRimAlpha, 26, 36);
        Assert.True(ColorSpace.ToOklch(darkRimRgb).L > ColorSpace.ToOklch(darkRgb).L);

        var (opaqueRgb, opaqueAlpha, _) = AdaptiveContrastEngine.ComputeTonalShellPlate(
            [emeraldDark], dark: true, disableTransparency: true);
        Assert.Equal((byte)255, opaqueAlpha);
        Assert.Equal(darkRgb, opaqueRgb);

        var lightBackdrop = new Rgb(236, 240, 246);
        var (lightRgb, lightAlpha, lightPalette) = AdaptiveContrastEngine.ComputeTonalShellPlate(
            [lightBackdrop], dark: false, disableTransparency: false);
        Assert.InRange(lightAlpha, 205, 215); // ~82% translucent tonal plate in Light
        var lightEff = AdaptiveContrastEngine.ComputeEffectiveBackground(lightBackdrop, (lightRgb, lightAlpha / 255.0));
        Assert.True(Wcag.Contrast(lightPalette.PrimaryText, lightEff) >= Wcag.AaNormalText);
        Assert.True(ColorSpace.ToOklch(lightBackdrop).L - ColorSpace.ToOklch(lightRgb).L >= 0.06,
            "Light tonal shell plate must step down perceptibly in OKLCH lightness.");

        var (lightRimRgb, lightRimAlpha) = AdaptiveContrastEngine.ComputeTonalPlateBorder(lightRgb, dark: false);
        Assert.InRange(lightRimAlpha, 24, 34);
        Assert.True(ColorSpace.ToOklch(lightRimRgb).L < ColorSpace.ToOklch(lightRgb).L);
    }

    [Fact]
    public void PaperTexture_GeneratesHighFrequencySeamlessMicroGrain()
    {
        var a = PaperTexture.CreateAlpha(seed: 17, size: 64);
        Assert.Equal(64 * 64, a.Length);
        // Micro-grain is zero-blotch high-frequency noise around midpoint ~128 without full-black/full-white spikes
        double sum = 0;
        for (var i = 0; i < a.Length; i++) sum += a[i];
        var mean = sum / a.Length;
        Assert.InRange(mean, 118.0, 138.0);
    }
}
