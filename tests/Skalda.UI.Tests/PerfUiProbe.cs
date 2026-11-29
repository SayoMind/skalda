using System.Diagnostics;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace Skalda.UI.Tests;

/// <summary>
/// Opens the large pages of a vault made by the view-model PerfProbe and prints how long the UI thread is busy.
/// Run on demand: SKALDA_PERF_VAULT=&lt;folder holding vault/ and settings/&gt; dotnet test --filter PerfUiProbe.
/// </summary>
[Collection("UI")]
public class PerfUiProbe
{
    [Fact]
    public void OpenLargePages()
    {
        var root = Environment.GetEnvironmentVariable("SKALDA_PERF_VAULT");
        if (string.IsNullOrEmpty(root) || !Directory.Exists(Path.Combine(root, "vault"))) return;

        var launch = Stopwatch.StartNew();
        using var s = new AppSession(root);
        Wait.UntilResponsive(s.MainWindow, TimeSpan.FromSeconds(60));
        Report("launch to responsive window", launch);

        Open(s, "Big page");
        Open(s, "Tasks page");
        Open(s, "Big page");

        // Typing in the 2,000-block page (Enter in the title moves to the first block): keys go through the real
        // editor and its 400 ms flush.
        Open(s, "Big page");
        var title = s.ById("PageTitleBox");
        title.Click();
        var step = Stopwatch.StartNew();
        Kbd.Type(VirtualKeyShort.RETURN);
        Wait.UntilResponsive(s.MainWindow, TimeSpan.FromSeconds(60));
        Report("Enter in title (caret to first block)", step);
        step.Restart();
        Kbd.Type("typed after a big page");
        Wait.UntilResponsive(s.MainWindow, TimeSpan.FromSeconds(60));
        Report("23 keys", step);
        Thread.Sleep(600); // let the buffered text flush
        step.Restart();
        Wait.UntilResponsive(s.MainWindow, TimeSpan.FromSeconds(60));
        Report("after flush until responsive", step);
        step.Restart();
        Kbd.Type(VirtualKeyShort.RETURN);
        Wait.UntilResponsive(s.MainWindow, TimeSpan.FromSeconds(60));
        Report("Enter in a block (new block)", step);
        s.Screenshot("perf-big-page");
    }

    private static int _shot;

    private static void Open(AppSession s, string title)
    {
        var item = s.Tree().FindFirstDescendant(cf => cf.ByControlType(ControlType.TreeItem).And(cf.ByName(title)))
            ?? throw new InvalidOperationException($"{title} not in tree");
        var sw = Stopwatch.StartNew();
        item.Click();
        Assert.True(AppSession.WaitUntil(() => s.Find("PageTitleBox")?.AsTextBox().Text == title, 60), $"{title} opens");
        Wait.UntilResponsive(s.MainWindow, TimeSpan.FromSeconds(60));
        Report($"open '{title}' until title shown and UI responsive", sw);
        s.Screenshot($"perf-open-{++_shot}-{title.Replace(' ', '-')}");
    }

    private static void Report(string label, Stopwatch sw)
    {
        var line = $"PERFUI {label}: {sw.Elapsed.TotalMilliseconds:F0} ms";
        Console.WriteLine(line);
        File.AppendAllText(Path.Combine(Path.GetTempPath(), "skalda-perf-ui.txt"), line + Environment.NewLine);
    }
}
