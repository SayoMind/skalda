using System.Text.Json;
using Skalda.Core.Localization;
using Skalda.UI.WinUI.Helpers;
using Skalda.ViewModels;
using Skalda.ViewModels.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Skalda.UI.WinUI.Services;

/// <summary>
/// <c>--audit-out file</c>: walks the live visual tree on every screen (pages, all database views, settings, search, trash,
/// the floating sidebar) and reports layout defects as JSON, then exits. UI tests run it at 1280×720 … 15360×8640.
/// Checks: elements outside the window that cannot be scrolled to, text that is cut off, controls that overlap,
/// click targets smaller than 32×32 and localized text that is trimmed.
/// </summary>
internal sealed class LayoutAuditRunner(MainWindow window, MainViewModel vm, string outPath, (double W, double H, double Scale)? simulated)
{
    private readonly List<Scenario> _scenarios = [];
    private FrameworkElement Root => window.AuditRoot;

    public async Task RunAsync()
    {
        try
        {
            await Settle(1200);
            await Audit("main");

            // every page and every database view
            foreach (var page in vm.Workspace.Blocks.GetPageTree().Take(10))
            {
                vm.OpenPage(page.Id);
                await Settle(700);
                await Audit("page:" + (page.Title.Length == 0 ? "untitled" : page.Title));
                if (vm.SelectedTab?.Database is { } db)
                    foreach (var view in db.Views.ToList())
                    {
                        db.SelectedView = view;
                        await Settle(700);
                        await Audit($"db:{view.Type}");
                    }
            }

            foreach (var category in vm.Settings.Categories)
            {
                vm.Settings.Open(category.Id);
                await Settle(500);
                await Audit("settings:" + category.Id);
            }
            vm.Settings.Close();

            vm.Search.Open();
            await Settle(500);
            await Audit("search");
            vm.Search.Close();

            vm.Trash.OpenCommand.Execute(null);
            await Settle(500);
            await Audit("trash");
            vm.Trash.IsOpen = false;

            if (vm.Metrics.SidebarOverlay)
            {
                vm.IsSidebarOpen = true;
                await Settle(500);
                await Audit("sidebar-overlay");
                vm.IsSidebarOpen = false;
            }
        }
        catch (Exception ex)
        {
            _scenarios.Add(new Scenario("runner-crash", 0, [new Issue("CRASH", ex.GetType().Name, ex.Message, 0, 0, 0, 0)]));
        }
        finally
        {
            window.DetachOverlayTransitions();
            Write();
            Application.Current.Exit();
        }
    }

    private async Task Settle(int ms)
    {
        await Task.Delay(ms);
        Root.UpdateLayout();
    }

    // ------------------------------------------------------------------ audit of one screen

    private Task Audit(string name)
    {
        var issues = new List<Issue>();
        var count = 0;
        var rootBounds = new Rect(0, 0, Root.ActualWidth, Root.ActualHeight);
        Walk(Root, issues, ref count, rootBounds, name);
        _scenarios.Add(new Scenario(name, count, issues));
        return Task.CompletedTask;
    }

    private static readonly HashSet<string> IgnoredButtons = ["CloseButton", "ScrollLeftButton", "ScrollRightButton", "ScrollLeft", "ScrollRight", "ScrollDown", "ScrollUp"];

    private void Walk(DependencyObject node, List<Issue> issues, ref int count, Rect rootBounds, string scenario)
    {
        if (node is FrameworkElement fe)
        {
            // Hover-only affordances (the block gutter) are audited as if the pointer were over them.
            if (fe.Visibility == Visibility.Collapsed || (fe.Opacity < 0.01 && fe.Name != "Gutter")) return;
            if (fe.ActualWidth > 0 && fe.ActualHeight > 0) { count++; Check(fe, issues, rootBounds); }
            CheckOverlaps(fe, issues);
        }
        var n = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < n; i++) Walk(VisualTreeHelper.GetChild(node, i), issues, ref count, rootBounds, scenario);
    }

    private Rect BoundsOf(FrameworkElement fe) =>
        fe.TransformToVisual(Root).TransformBounds(new Rect(0, 0, fe.ActualWidth, fe.ActualHeight));

    private void Check(FrameworkElement fe, List<Issue> issues, Rect root)
    {
        var b = BoundsOf(fe);
        // Hidden tab pages and recycled list items are parked thousands of DIPs away; they are not on screen.
        if (b.Right < root.Left - 2000 || b.Bottom < root.Top - 2000) return;
        var interactive = fe is Button or ToggleButton or CheckBox or ComboBox or TextBox or NumberBox or ToggleSwitch or AppBarButton or TabViewItem;

        // 1. outside the window and not reachable by scrolling
        if (interactive || fe is TextBlock)
        {
            // Recycled items of virtualized lists are parked thousands of DIPs away; they are not on screen, so they are not defects.
            var parked = b.Right < root.Left - 2000 || b.Bottom < root.Top - 2000;
            var horizontalOut = !parked && (b.Right > root.Right + 1.5 || b.Left < root.Left - 1.5);
            var verticalOut = !parked && (b.Bottom > root.Bottom + 1.5 || b.Top < root.Top - 1.5);
            if ((horizontalOut && !Scrollable(fe, horizontal: true)) || (verticalOut && !Scrollable(fe, horizontal: false)))
                issues.Add(Describe("OFFSCREEN", fe, b));
        }

        // 1b. cut off by an ancestor that clips: list items, buttons, tabs, and scroll viewers that cannot scroll sideways
        if (interactive || fe is TextBlock || fe is ScrollViewer)
            foreach (var clip in ClippingAncestors(fe))
            {
                var cb = BoundsOf(clip);
                if (clip is ScrollViewer sv)
                {
                    // the nearest scroll viewer that scrolls sideways takes care of anything wider than itself
                    var canScroll = sv.HorizontalScrollMode != ScrollMode.Disabled && sv.HorizontalScrollBarVisibility != ScrollBarVisibility.Disabled;
                    if (canScroll) break;
                }
                if (b.Right > cb.Right + 1.5 || b.Left < cb.Left - 1.5)
                {
                    issues.Add(Describe("CLIPPED_BY_PARENT", fe, b));
                    break;
                }
            }

        // 2. click targets
        if (fe is Button or ToggleButton or CheckBox or ComboBox or ToggleSwitch or AppBarButton && !IgnoredButtons.Contains(fe.Name) && !InsideTabHeader(fe) && !HoverAffordance(fe))
            if (fe.ActualWidth < 31.5 || fe.ActualHeight < 31.5)
                issues.Add(Describe("SMALL_TARGET", fe, b));

        // 3. text
        if (fe is TextBlock tb && !string.IsNullOrEmpty(tb.Text)) CheckText(tb, issues, b);
    }

    /// <summary>
    /// The block gutter (+ and drag handle) and the table row handles: pointer-only shortcuts next to the content. Every
    /// one of their commands is also on the keyboard and in the context menu, so they may be narrower than 32 DIPs.
    /// </summary>
    private static bool HoverAffordance(FrameworkElement fe) =>
        fe.Tag as string == "hover-affordance" || VisualTreeHelper.GetParent(fe) is FrameworkElement { Name: "Gutter" };

    /// <summary>The close button inside a tab header is part of the standard TabView template (20×20 by design).</summary>
    private static bool InsideTabHeader(FrameworkElement fe) => fe.Name == "CloseButton";

    private IEnumerable<FrameworkElement> ClippingAncestors(FrameworkElement fe)
    {
        // Only ancestors inside the app: the real window can be smaller than a simulated 4K/8K/16K layout.
        for (var p = VisualTreeHelper.GetParent(fe); p is not null && !ReferenceEquals(p, Root); p = VisualTreeHelper.GetParent(p))
            if (p is ListViewItem or ComboBoxItem or TabViewItem or ScrollViewer or Button or ToggleButton)
                yield return (FrameworkElement)p;
    }

    private static bool Scrollable(FrameworkElement fe, bool horizontal)
    {
        for (DependencyObject? p = VisualTreeHelper.GetParent(fe); p is not null; p = VisualTreeHelper.GetParent(p))
            if (p is ScrollViewer sv)
            {
                var mode = horizontal ? sv.HorizontalScrollMode : sv.VerticalScrollMode;
                var bars = horizontal ? sv.HorizontalScrollBarVisibility : sv.VerticalScrollBarVisibility;
                if (mode != ScrollMode.Disabled && bars != ScrollBarVisibility.Disabled) return true;
            }
        return false;
    }

    private static void CheckText(TextBlock tb, List<Issue> issues, Rect b)
    {
        var localized = !string.IsNullOrEmpty(Loc.GetText(tb));
        var probe = new TextBlock
        {
            Text = tb.Text, FontSize = tb.FontSize, FontFamily = tb.FontFamily, FontWeight = tb.FontWeight, FontStyle = tb.FontStyle,
            TextWrapping = tb.TextWrapping, MaxLines = tb.MaxLines, LineStackingStrategy = tb.LineStackingStrategy,
        };
        if (tb.TextWrapping == TextWrapping.NoWrap)
        {
            probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var needed = probe.DesiredSize.Width;
            if (tb.TextTrimming == TextTrimming.None && needed > tb.ActualWidth + 1.5)
                issues.Add(new Issue("CLIPPED_TEXT", nameof(TextBlock), $"{Trunc(tb.Text)} [need {needed:0.0}, have {tb.ActualWidth:0.0}]", b.X, b.Y, b.Width, b.Height));
            else if (localized && tb.IsTextTrimmed)
                issues.Add(new Issue("TRIMMED_UI_TEXT", nameof(TextBlock), Trunc(tb.Text), b.X, b.Y, b.Width, b.Height));
        }
        else if (tb.ActualWidth > 0)
        {
            probe.Measure(new Size(tb.ActualWidth + 2, double.PositiveInfinity)); // 2 DIPs of tolerance for layout rounding
            if (probe.DesiredSize.Height > tb.ActualHeight + 2 && tb.MaxLines == 0)
                issues.Add(new Issue("CLIPPED_TEXT", nameof(TextBlock), $"{Trunc(tb.Text)} [wrap={tb.TextWrapping}, need h {probe.DesiredSize.Height:0.0}, have h {tb.ActualHeight:0.0}, w {tb.ActualWidth:0.0}]", b.X, b.Y, b.Width, b.Height));
        }
    }

    /// <summary>Siblings in a stack or in different grid cells must not cover each other.</summary>
    private void CheckOverlaps(FrameworkElement fe, List<Issue> issues)
    {
        if (fe is not (StackPanel or Grid)) return;
        var kids = new List<(FrameworkElement El, Rect B)>();
        foreach (var c in ((Panel)fe).Children)
        {
            if (c is not FrameworkElement k || k.Visibility == Visibility.Collapsed || (k.Opacity < 0.01 && k.Name != "Gutter") || k.ActualWidth < 1 || k.ActualHeight < 1) continue;
            if (k is Microsoft.UI.Xaml.Shapes.Shape) continue; // scrims, lines, drop indicators
            kids.Add((k, BoundsOf(k)));
        }
        for (var i = 0; i < kids.Count; i++)
            for (var j = i + 1; j < kids.Count; j++)
            {
                var (a, ab) = kids[i];
                var (c, cb) = kids[j];
                if (fe is Grid && (SameCell(a, c) || Spans(a) || Spans(c))) continue;
                var ix = Math.Min(ab.Right, cb.Right) - Math.Max(ab.Left, cb.Left);
                var iy = Math.Min(ab.Bottom, cb.Bottom) - Math.Max(ab.Top, cb.Top);
                if (ix > 4 && iy > 4)
                    issues.Add(new Issue("OVERLAP", $"{a.GetType().Name}/{c.GetType().Name}", $"{Name(a)} × {Name(c)}", Math.Max(ab.Left, cb.Left), Math.Max(ab.Top, cb.Top), ix, iy));
            }
    }

    private static bool SameCell(FrameworkElement a, FrameworkElement b) => Grid.GetRow(a) == Grid.GetRow(b) && Grid.GetColumn(a) == Grid.GetColumn(b);
    private static bool Spans(FrameworkElement e) => Grid.GetRowSpan(e) > 1 || Grid.GetColumnSpan(e) > 1;

    private Issue Describe(string kind, FrameworkElement fe, Rect b) => new(kind, fe.GetType().Name, Name(fe), b.X, b.Y, b.Width, b.Height);

    private static string Name(FrameworkElement fe)
    {
        var id = Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(fe);
        var name = Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(fe);
        var text = fe is TextBlock t ? t.Text : fe is ContentControl { Content: string s } ? s : "";
        return Trunc(string.Join(" | ", new[] { fe.Name, id, name, text }.Where(x => !string.IsNullOrEmpty(x)).Distinct()));
    }

    private static string Trunc(string s) => s.Length > 70 ? s[..70] + "…" : s;

    // ------------------------------------------------------------------ report

    private void Write()
    {
        var m = vm.Metrics;
        var report = new
        {
            viewport = simulated is { } s ? $"{s.W:0}x{s.H:0}dip@{s.Scale:0.##}" : $"{Root.ActualWidth:0}x{Root.ActualHeight:0}dip",
            language = L.Service.LanguageTag,
            mode = m.Mode.ToString(),
            uiZoom = m.UiZoom,
            widthDip = m.WidthDip,
            heightDip = m.HeightDip,
            issueCount = _scenarios.Sum(x => x.Issues.Count),
            scenarios = _scenarios,
        };
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        var tmp = outPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        File.Move(tmp, outPath, overwrite: true);
    }

    private sealed record Scenario(string Name, int Elements, List<Issue> Issues);
    private sealed record Issue(string Kind, string Type, string Element, double X, double Y, double W, double H);
}
