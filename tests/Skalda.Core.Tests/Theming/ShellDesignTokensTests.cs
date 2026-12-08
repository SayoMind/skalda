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
    public void ComputeTonalShellPlate_AdaptsHueAndLightnessInDarkAndLight_WithWcagAaContrast()
    {
        var emeraldDark = new Rgb(14, 38, 30);
        var (darkRgb, darkAlpha, darkPalette) = AdaptiveContrastEngine.ComputeTonalShellPlate(
            [emeraldDark], dark: true, disableTransparency: false);

        Assert.InRange(darkAlpha, 165, 180); // ~68% translucent
        Assert.True(darkRgb.G > darkRgb.R && darkRgb.G >= darkRgb.B, $"Emerald dark plate must preserve green tint: {darkRgb}");
        var darkEff = AdaptiveContrastEngine.ComputeEffectiveBackground(emeraldDark, (darkRgb, darkAlpha / 255.0));
        Assert.True(Wcag.Contrast(darkPalette.PrimaryText, darkEff) >= Wcag.AaNormalText);

        var (opaqueRgb, opaqueAlpha, _) = AdaptiveContrastEngine.ComputeTonalShellPlate(
            [emeraldDark], dark: true, disableTransparency: true);
        Assert.Equal((byte)255, opaqueAlpha);
        Assert.Equal(darkRgb, opaqueRgb);

        var lightBackdrop = new Rgb(236, 240, 246);
        var (lightRgb, lightAlpha, lightPalette) = AdaptiveContrastEngine.ComputeTonalShellPlate(
            [lightBackdrop], dark: false, disableTransparency: false);
        Assert.InRange(lightAlpha, 165, 180);
        var lightEff = AdaptiveContrastEngine.ComputeEffectiveBackground(lightBackdrop, (lightRgb, lightAlpha / 255.0));
        Assert.True(Wcag.Contrast(lightPalette.PrimaryText, lightEff) >= Wcag.AaNormalText);
        Assert.True(ColorSpace.ToOklch(lightRgb).L < ColorSpace.ToOklch(lightBackdrop).L,
            "Light tonal shell plate must step down slightly in OKLCH lightness.");
    }
}
