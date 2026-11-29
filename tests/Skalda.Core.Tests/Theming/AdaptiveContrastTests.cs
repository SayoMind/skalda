using Skalda.Core.Identity;
using Skalda.Core.Theming;

namespace Skalda.Core.Tests.Theming;

public class AdaptiveContrastTests
{
    [Fact]
    public void AdaptivePalette_MeetsWcagAaTextAndUiComponent_OnAllPagePresetsLightAndDark()
    {
        foreach (var dark in new[] { false, true })
        {
            foreach (var preset in PageColors.Presets)
            {
                var palette = PageColors.Adapt(preset.Key, dark)!;
                var adaptive = Wcag.ComputeAdaptivePalette(palette.Background);

                Assert.True(Wcag.Contrast(adaptive.PrimaryText, palette.Background) >= Wcag.AaNormalText,
                    $"{preset.Key} dark={dark} primary");
                Assert.True(Wcag.Contrast(adaptive.SecondaryText, palette.Background) >= Wcag.AaNormalText,
                    $"{preset.Key} dark={dark} secondary");
                Assert.True(Wcag.Contrast(adaptive.PlaceholderText, palette.Background) >= Wcag.AaNormalText,
                    $"{preset.Key} dark={dark} placeholder");
                Assert.True(Wcag.Contrast(adaptive.Icon, palette.Background) >= Wcag.AaNormalText,
                    $"{preset.Key} dark={dark} icon");
                Assert.True(Wcag.Contrast(adaptive.Border, palette.Background) >= Wcag.AaUiComponent,
                    $"{preset.Key} dark={dark} border");
            }
        }
    }

    [Fact]
    public void AdaptivePalette_MeetsWcagAa_AcrossArbitraryExtremeSurfacesAndZenGradients()
    {
        Rgb[] extremes =
        [
            new(0, 0, 0), new(255, 255, 255), new(255, 0, 0),
            new(0, 255, 0), new(0, 0, 255), new(255, 230, 0),
            new(18, 18, 18), new(243, 243, 243),
        ];

        foreach (var bg in extremes)
        {
            var adaptive = Wcag.ComputeAdaptivePalette(bg);
            Assert.True(Wcag.Contrast(adaptive.PrimaryText, bg) >= Wcag.AaNormalText);
            Assert.True(Wcag.Contrast(adaptive.PlaceholderText, bg) >= Wcag.AaNormalText);
            Assert.True(Wcag.Contrast(adaptive.Icon, bg) >= Wcag.AaNormalText);
            Assert.True(Wcag.Contrast(adaptive.Border, bg) >= Wcag.AaUiComponent);
        }

        // Zen gradient stops in both themes maintain AA contrast across all sampled stops simultaneously
        var spec = new ThemeSpec { Enabled = true, Colors = ["#FF4D6D", "#4361EE"], Zone = GradientZone.Frame };
        foreach (var dark in new[] { false, true })
        {
            var gen = GradientEngine.Generate(spec, dark);
            var stops = gen.Sample(5).Select(s => s.Color).ToList();
            var topBarAdaptive = Wcag.ComputeAdaptivePalette(stops);
            Assert.True(Wcag.MinContrast(topBarAdaptive.PrimaryText, stops) >= Wcag.AaNormalText);
            Assert.True(Wcag.MinContrast(topBarAdaptive.Icon, stops) >= Wcag.AaNormalText);
            Assert.True(Wcag.MinContrast(topBarAdaptive.Border, stops) >= Wcag.AaUiComponent);
        }
    }

    [Fact]
    public void HeaderScrim_AdaptiveInk_ReadsAtAaOverBlackAndWhiteExtremeCovers()
    {
        foreach (var dark in new[] { false, true })
        {
            var scrim = HeaderPlates.ScrimColor(dark);
            var alpha = HeaderPlates.ScrimOpacity(dark);
            var overBlack = Wcag.CompositeOver(scrim, alpha, new Rgb(0, 0, 0));
            var overWhite = Wcag.CompositeOver(scrim, alpha, new Rgb(255, 255, 255));
            var adaptive = Wcag.ComputeAdaptivePalette([overBlack, overWhite]);
            Assert.True(Wcag.MinContrast(adaptive.Icon, [overBlack, overWhite]) >= Wcag.AaNormalText);
            Assert.True(adaptive.IsDarkSurface == dark);
        }
    }

    [Fact]
    public void IdentityService_VerifyPin_ValidatesWithoutMutatingSession()
    {
        var dir = Path.Combine(Path.GetTempPath(), "skalda-core-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var id = new IdentityService(Path.Combine(dir, "profiles.json"), new PlainSecretProtector(), new NoDomain());
            var locked = id.CreateLocalProfile("Locked", null, null, "4321");
            var open = id.CreateLocalProfile("Open", null, null, null);

            Assert.Equal(open.Id, id.Current!.Id);
            Assert.False(id.VerifyPin(locked.Id, "0000"));
            Assert.False(id.VerifyPin(locked.Id, null));
            Assert.True(id.VerifyPin(locked.Id, "4321"));
            Assert.True(id.VerifyPin(open.Id, null));
            Assert.Equal(open.Id, id.Current!.Id);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    private sealed class NoDomain : IDomainProvider
    {
        public DomainInfo GetDomainInfo() => new(false, null);
        public DomainUser? GetCurrentUser() => null;
        public DomainUser? Authenticate(string login, string password, string? server = null) => null;
    }
}
