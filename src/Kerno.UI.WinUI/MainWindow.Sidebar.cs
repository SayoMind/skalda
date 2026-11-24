using System.Numerics;
using Kerno.UI.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Kerno.UI.WinUI;

/// <summary>
/// The sidebar's two shapes. Open: search, favorites, the page tree ("Workspace") and, at the bottom, four equal 36×36 buttons in one
/// row — the avatar (account switcher), Templates, Trash, Settings. Closed (and always in the compact layout, where the open sidebar
/// floats over the page): a 52 DIP rail with the search magnifier and the same four buttons in a column.
/// <para>
/// Everything starts on one vertical line: the left edge of the sidebar button in the title strip (8 DIP from the window edge). The
/// search field, the row of four and the rail column share that X, so the buttons never drift to the middle of the sidebar.
/// </para>
/// <para>
/// The four buttons glide between the row and the column on a spring (<see cref="Helpers.Motion.SpringFrom"/>: a XAML render
/// transform, so the area that takes the click moves together with the pixels on every frame).
/// </para>
/// </summary>
public sealed partial class MainWindow
{
    public const double RailWidth = 52;
    private bool? _railShown;

    /// <summary>True when the docked column shows the rail (sidebar closed, or the compact layout where the open sidebar floats).</summary>
    private bool RailMode => !ViewModel.IsSidebarOpen || ViewModel.Metrics.SidebarOverlay;

    /// <summary>Lays the docked sidebar out as the full panel or as the rail.</summary>
    private void ApplySidebarShape()
    {
        var overlayOpen = ViewModel.Metrics.SidebarOverlay && ViewModel.IsSidebarOpen;
        // the floating sidebar (compact layout) is always the full panel; the docked one follows open / closed
        var rail = !ViewModel.IsSidebarOpen && !overlayOpen;
        if (_railShown == rail) return;
        var animate = _railShown is not null;
        _railShown = rail;

        var before = animate ? FooterIconPositions() : null;

        SidebarTreeArea.Visibility = rail ? Visibility.Collapsed : Visibility.Visible;
        SidebarSearchLabel.Visibility = rail ? Visibility.Collapsed : Visibility.Visible;
        SidebarSearchShortcut.Visibility = rail ? Visibility.Collapsed : Visibility.Visible;
        SidebarSearchContent.ColumnSpacing = rail ? 0 : 8;
        SidebarSearchButton.HorizontalAlignment = rail ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        SidebarSearchButton.HorizontalContentAlignment = rail ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        SidebarSearchButton.Width = rail ? 36 : double.NaN;
        SidebarSearchButton.Padding = rail ? new Thickness(0) : new Thickness(10, 0, 10, 0);
        SidebarSearchButton.Margin = rail ? new Thickness(0, 0, 0, 4) : new Thickness(0, 0, 4, 4);

        // row of four ↔ column of four, both on the sidebar button's left line
        var buttons = FooterButtons();
        for (var i = 0; i < buttons.Length; i++)
        {
            Grid.SetRow(buttons[i], rail ? i : 0);
            Grid.SetColumn(buttons[i], rail ? 0 : i);
        }

        ToolTipService.SetToolTip(SidebarSearchButton, Kerno.Core.Localization.L.T("shell.searchTip"));
        // the floating sidebar of the compact layout slides in as a whole: its buttons simply take their places
        if (before is not null && !ViewModel.Metrics.SidebarOverlay) GlideFooterIcons(before);
        else ResetFooterGlide();
    }

    /// <summary>Stops any glide and puts every footer button exactly at its layout place.</summary>
    private void ResetFooterGlide()
    {
        foreach (var b in FooterButtons())
        {
            Helpers.Motion.Stop(b);
            if (b.RenderTransform is TranslateTransform t) { t.X = 0; t.Y = 0; }
        }
    }

    private Button[] FooterButtons() => [ProfileButton, TemplatesButton, TrashButton, SettingsButton];

    /// <summary>Where each footer button is now, relative to the sidebar, without any running glide.</summary>
    private Vector2[] FooterIconPositions() =>
        FooterButtons().Select(b =>
        {
            try
            {
                var p = b.TransformToVisual(Sidebar).TransformPoint(new Windows.Foundation.Point(0, 0));
                var t = b.RenderTransform as TranslateTransform;
                return new Vector2((float)(p.X - (t?.X ?? 0)), (float)(p.Y - (t?.Y ?? 0)));
            }
            catch (ArgumentException) { return Vector2.Zero; }
        }).ToArray();

    /// <summary>
    /// Each button jumps back to where it was, then a spring carries it to its new place (row ↔ column). The buttons start a few
    /// milliseconds apart, so the four move as a soft wave. Instant when animations are off (Settings → Animations).
    /// </summary>
    private void GlideFooterIcons(Vector2[] before)
    {
        if (!AnimationConfigService.IsEnabled) return;
        Sidebar.UpdateLayout();
        var after = FooterIconPositions();
        var buttons = FooterButtons();
        for (var i = 0; i < buttons.Length; i++)
        {
            var b = buttons[i];
            var delta = before[i] - after[i];
            if (delta.LengthSquared() < 0.25f) continue;
            if (b.RenderTransform is not TranslateTransform t) b.RenderTransform = t = new TranslateTransform();
            t.X = delta.X;
            t.Y = delta.Y;
            var delay = TimeSpan.FromMilliseconds(18 * i * AnimationConfigService.AnimationSpeedMultiplier);
            var timer = DispatcherQueue.CreateTimer();
            timer.Interval = delay == TimeSpan.Zero ? TimeSpan.FromMilliseconds(1) : delay;
            timer.IsRepeating = false;
            timer.Tick += (_, _) => Helpers.Motion.SpringFrom(b, new Vector2((float)t.X, (float)t.Y));
            timer.Start();
        }
    }

    /// <summary>For the UI tests: the left edge (window DIPs) of the sidebar button and of each footer button.</summary>
    internal (double Toggle, double[] Footer)? SidebarLeftLine()
    {
        try
        {
            double X(FrameworkElement e) => e.TransformToVisual(RootGrid).TransformPoint(new Windows.Foundation.Point(0, 0)).X;
            return (X(SidebarToggleButton), FooterButtons().Select(b => X(b)).ToArray());
        }
        catch (ArgumentException) { return null; }
    }
}
