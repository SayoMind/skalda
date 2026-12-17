using System.Text.RegularExpressions;
using Skalda.Core.Theming;

namespace Skalda.ViewModels.Tests;

/// <summary>
/// One tempo for every transition. The presets (Core MotionTokens) are short and share the start-up entrance's time and curve, every
/// overlay (Settings, Trash, Search) goes through the one GPU overlay preset, and nothing in the WinUI sources brings back a slow XAML
/// storyboard or a long hand-written duration.
/// </summary>
public class AnimationConsistencyTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Skalda.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Skalda.sln not found");
    }

    private static string Ui(string relative) => File.ReadAllText(Path.Combine(RepoRoot(), "src", "Skalda.UI.WinUI", relative));

    private static IEnumerable<string> UiFiles(string pattern) =>
        Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src", "Skalda.UI.WinUI"), pattern, SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar));

    [Fact]
    public void EveryPreset_IsShort_AndScalesToZero()
    {
        foreach (var (name, p) in MotionTokens.All)
        {
            Assert.True(p.EnterMs is > 0 and <= MotionTokens.MaxTransitionMs, $"{name} enters in {p.EnterMs} ms");
            Assert.True(p.ExitMs is > 0 and <= MotionTokens.MaxTransitionMs, $"{name} leaves in {p.ExitMs} ms");
            Assert.Equal((TimeSpan.Zero, TimeSpan.Zero), p.At(0)); // animations off: instant
            Assert.Equal(TimeSpan.FromMilliseconds(p.EnterMs * 2), p.At(2).Enter); // one multiplier for everything
        }
        Assert.True(MotionTokens.SpringSettleMs() <= MotionTokens.MaxTransitionMs, $"the spring settles in {MotionTokens.SpringSettleMs():0} ms");
        Assert.Equal(0, MotionTokens.SpringSettleMs(0));
    }

    [Fact]
    public void Overlays_MatchTheStartUpEntrance_OnTheGpu()
    {
        var entrance = MotionTokens.WindowEntrance;
        var overlay = MotionTokens.OverlayTransition;
        Assert.Equal(entrance.EnterMs, overlay.EnterMs); // the same tempo as the main window's start
        Assert.InRange(overlay.EnterMs, 160, 220);
        Assert.Equal(0.97, overlay.FromScale, 3);
        Assert.Equal(MotionTokens.FlyoutTransition.EnterMs, overlay.EnterMs);
        Assert.Equal((0.16, 1.0, 0.3, 1.0), MotionTokens.Decelerate);
    }

    [Fact]
    public void SettingsTrashAndSearch_UseTheOneOverlayPreset_AndSettingsIsPrewarmed()
    {
        var main = Ui("MainWindow.xaml.cs");
        Assert.Contains("Helpers.Motion.Overlay(SettingsOverlay, SettingsOverlay.PanelElement", main);
        Assert.Contains("Helpers.Motion.Overlay(TrashOverlay, TrashPanelBorder", main);
        Assert.Contains("Helpers.Motion.Overlay(SearchOverlay, SearchPanelBorder", main);
        Assert.Contains("Helpers.Motion.Prewarm(SettingsOverlay)", main);
        // the settings panel no longer starts its own spring pop from a Visibility callback (the cold-layout stall)
        Assert.DoesNotContain("Motion.Pop(Panel)", Ui(Path.Combine("Views", "SettingsView.xaml.cs")));
        var motion = Ui(Path.Combine("Helpers", "Motion.cs"));
        Assert.Contains("MotionTokens.OverlayTransition", motion);
        Assert.Contains("CreateScopedBatch", motion); // the exit runs on the composition thread too
    }

    [Fact]
    public void NoXamlStoryboards_AndNoLongHandWrittenDurations()
    {
        foreach (var f in UiFiles("*.xaml"))
        {
            var text = File.ReadAllText(f);
            Assert.DoesNotContain("<Storyboard", text);
            Assert.False(Regex.IsMatch(text, @"Duration=""0:0:0?[0-9]\.[2-9]"), $"{Path.GetFileName(f)} has a slow XAML duration");
        }
        // Duration(…) literals in code: every transition at 1× stays under the cap; the save icon's breathing loop (not a transition) is
        // the one allowed long period
        var literal = new Regex(@"AnimationConfigService\.Duration\((\d+(?:\.\d+)?)\)");
        foreach (var f in UiFiles("*.cs"))
            foreach (Match m in literal.Matches(File.ReadAllText(f)))
            {
                var ms = double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                var allowed = Path.GetFileName(f) == "PageView.xaml.cs" && ms == 900;
                Assert.True(allowed || ms <= MotionTokens.MaxTransitionMs, $"{Path.GetFileName(f)}: Duration({ms})");
            }
    }
}
