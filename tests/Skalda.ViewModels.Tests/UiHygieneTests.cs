using System.Text.RegularExpressions;

namespace Skalda.ViewModels.Tests;

/// <summary>Rules for the UI chrome that a compiler cannot check: vector icons only, no tiny fixed sizes for clickable things.</summary>
public class UiHygieneTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Skalda.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Skalda.sln not found");
    }

    private static IEnumerable<string> Sources(string pattern) =>
        Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src", "Skalda.UI.WinUI"), pattern, SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    [Fact]
    public void ChromeIcons_AreVectors_NotBitmaps()
    {
        // Raster icons blur on 8K/16K and at 250-400% scaling. User content (cover images, attachments) is naturally raster.
        var offenders = new List<string>();
        foreach (var f in Sources("*.xaml"))
        {
            var text = File.ReadAllText(f);
            if (text.Contains("<BitmapIcon", StringComparison.Ordinal)) offenders.Add(Path.GetFileName(f) + ": BitmapIcon");
            foreach (Match m in Regex.Matches(text, @"<Image\b[^>]*Source=""ms-appx:[^""]*\.(png|jpg|jpeg|bmp|ico|gif)""", RegexOptions.IgnoreCase))
                offenders.Add(Path.GetFileName(f) + ": " + m.Value);
        }
        Assert.Empty(offenders);
    }

    [Fact]
    public void ClickableControls_DoNotRequestSmallerThan32()
    {
        var offenders = new List<string>();
        foreach (var f in Sources("*.cs").Concat(Sources("*.xaml")))
        {
            if (f.EndsWith("LayoutAuditRunner.cs", StringComparison.Ordinal)) continue;
            foreach (Match m in Regex.Matches(File.ReadAllText(f), @"(?:Min(?:Width|Height)\s*[=:]\s*|Min(?:Width|Height)="")(?<n>\d+(?:\.\d+)?)""?"))
                if (double.Parse(m.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture) is > 0 and < 32 && m.Value.Contains("Min", StringComparison.Ordinal))
                    offenders.Add($"{Path.GetFileName(f)}: {m.Value}");
        }
        // Two non-clickable elements are allowed to be smaller: the list number of a numbered block and the frame of a synced block.
        Assert.True(offenders.Count <= 2, "Min* values below 32: " + string.Join(", ", offenders));
    }
}
