using System.Drawing;
using FlaUI.Core.AutomationElements;
using Skalda.Core.Theming;

namespace Skalda.UI.Tests;

/// <summary>
/// Rendered pixels, not resources: the text typed into the page title and into a block must stand out from its background by at
/// least WCAG AA (4.5:1) in the light and the dark theme, with and without the gradient, and the page surface must be opaque.
/// </summary>
[Collection("UI")]
public class ThemeContrastTests
{
    private static AppSession Start(string theme, bool gradient)
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "settings"));
        var appearance = gradient
            ? """, "appearance": { "backdrop": "acrylic", "gradient": { "name": "Test", "colors": ["#FF3D7F", "#FFB830", "#2EC4B6"], "enabled": true, "zone": "Workspace", "intensity": 1.0 } }"""
            : "";
        File.WriteAllText(Path.Combine(root, "settings", "settings.json"), $$"""{ "theme": "{{theme}}"{{appearance}} }""");
        return new AppSession(root);
    }

    private static Bitmap Capture(AppSession s) => new(s.Screenshot("contrast-" + Guid.NewGuid().ToString("N")[..8]));

    private static Rectangle Relative(AppSession s, AutomationElement e)
    {
        var w = s.MainWindow.BoundingRectangle;
        var r = e.BoundingRectangle;
        return new Rectangle(r.Left - w.Left, r.Top - w.Top, r.Width, r.Height);
    }

    /// <summary>Background = the most common color in the box; text = the pixel that differs from it the most.</summary>
    private static double TextContrast(Bitmap bmp, Rectangle box)
    {
        var counts = new Dictionary<int, int>();
        var pixels = new List<Color>();
        for (var y = Math.Max(0, box.Top + 2); y < Math.Min(bmp.Height, box.Bottom - 2); y++)
            for (var x = Math.Max(0, box.Left + 2); x < Math.Min(bmp.Width, box.Right - 2); x++)
            {
                var c = bmp.GetPixel(x, y);
                pixels.Add(c);
                counts[c.ToArgb()] = counts.GetValueOrDefault(c.ToArgb()) + 1;
            }
        var bg = Color.FromArgb(counts.MaxBy(kv => kv.Value).Key);
        var bgRgb = new Rgb(bg.R, bg.G, bg.B);
        return pixels.Max(p => Wcag.Contrast(new Rgb(p.R, p.G, p.B), bgRgb));
    }

    [Theory]
    [InlineData("light", false)]
    [InlineData("dark", false)]
    [InlineData("light", true)]
    [InlineData("dark", true)]
    public void TypedTitleAndBlockText_MeetWcagAA_AndThePageIsOpaque(string theme, bool gradient)
    {
        using var s = Start(theme, gradient);
        var title = s.ById("PageTitleBox");
        title.Click();
        Kbd.Type(" Contrast");
        var block = s.ById("BlockText");
        block.Click();
        Kbd.Type("Readable text WWWW");
        title.Click(); // the title keeps focus while measured: the focused state is the one that went white on white
        Thread.Sleep(400);

        using var bmp = Capture(s);
        var titleContrast = TextContrast(bmp, Relative(s, title));
        var blockContrast = TextContrast(bmp, Relative(s, block));
        Assert.True(titleContrast >= 4.5, $"title text contrast {titleContrast:0.00}:1 in {theme} (gradient {gradient})");
        Assert.True(blockContrast >= 4.5, $"block text contrast {blockContrast:0.00}:1 in {theme} (gradient {gradient})");

        // the page surface right of the text column is the exact opaque page color (no gradient or wallpaper shining through)
        var tabs = Relative(s, s.ById("PageTabs"));
        var window = s.MainWindow.BoundingRectangle;
        Assert.True(window.Bottom - (tabs.Bottom + window.Top) < 20, $"the page reaches the bottom of the window (tabs end {tabs.Bottom}, window {window.Height})");
        // inside the raised sheet (it has 6 DIPs of room on the right and bottom), away from its rounded corner
        var sample = bmp.GetPixel(Math.Min(tabs.Right, bmp.Width) - 40, Math.Min(tabs.Bottom, bmp.Height) - 40);
        var expected = theme == "light" ? Color.FromArgb(255, 0xFA, 0xF7, 0xF1) : Color.FromArgb(255, 0x25, 0x20, 0x1C);
        // the paper texture may shift a channel by up to ~3 %; a gradient or the wallpaper would shift it far more
        var off = Math.Max(Math.Abs(sample.R - expected.R), Math.Max(Math.Abs(sample.G - expected.G), Math.Abs(sample.B - expected.B)));
        Assert.True(off <= 10, $"page surface {sample} should be {expected} (±10 for the paper texture) in {theme} (gradient {gradient})");
    }
}
