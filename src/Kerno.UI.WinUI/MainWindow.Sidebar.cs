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
    /// <summary>The rail: the 8 DIP left line + the footer plate (36 DIP buttons, 4 DIP padding, 1 DIP stroke = 46 DIP).</summary>
    public const double RailWidth = 54;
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
        var cardBefore = new Windows.Foundation.Size(FooterCard.ActualWidth, FooterCard.ActualHeight);

        SidebarTreeArea.Visibility = rail ? Visibility.Collapsed : Visibility.Visible;
        SidebarSearchLabel.Visibility = rail ? Visibility.Collapsed : Visibility.Visible;
        SidebarSearchShortcut.Visibility = rail ? Visibility.Collapsed : Visibility.Visible;
        SidebarSearchContent.ColumnSpacing = rail ? 0 : 8;
        SidebarSearchButton.HorizontalAlignment = rail ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        SidebarSearchButton.HorizontalContentAlignment = rail ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        SidebarSearchButton.Width = rail ? 36 : double.NaN;
        SidebarSearchButton.Padding = rail ? new Thickness(0) : new Thickness(10, 0, 10, 0);
        SidebarSearchButton.Margin = rail ? new Thickness(0, 0, 0, 4) : new Thickness(0, 0, 4, 4);

        // row of four ↔ column of four, both on the sidebar button's left line; the empty rows (or columns) of the other shape must not
        // add their spacing, or the plate would be 12 DIP too tall (or too wide for the rail)
        FooterIcons.RowSpacing = rail ? 4 : 0;
        FooterIcons.ColumnSpacing = rail ? 0 : 4;
        var buttons = FooterButtons();
        for (var i = 0; i < buttons.Length; i++)
        {
            Grid.SetRow(buttons[i], rail ? i : 0);
            Grid.SetColumn(buttons[i], rail ? 0 : i);
        }

        ToolTipService.SetToolTip(SidebarSearchButton, Kerno.Core.Localization.L.T("shell.searchTip"));
        // the floating sidebar of the compact layout slides in as a whole: its buttons simply take their places
        if (before is not null && !ViewModel.Metrics.SidebarOverlay)
        {
            GlideFooterIcons(before);
            MorphFooterCard(cardBefore, rail);
        }
        else
        {
            ResetFooterGlide();
            ShapeFooterCard(rail);
        }
    }

    /// <summary>The plate's resting shape: as wide as the panel (like the branch plates above) when open, the rail's column when closed.</summary>
    private void ShapeFooterCard(bool rail)
    {
        Helpers.Motion.Stop(FooterCard);
        FooterCard.Width = double.NaN;
        FooterCard.Height = double.NaN;
        FooterCard.HorizontalAlignment = rail ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        FooterCard.Margin = rail ? new Thickness(0, 8, 0, 0) : new Thickness(0, 8, 4, 0);
    }

    /// <summary>
    /// The plate changes shape with inertia: it is held at its old size, the new layout is measured, and a spring carries its width and
    /// height to the new size (from a horizontal plate under the row to a vertical one around the column, and back), together with the
    /// buttons' glide; then it returns to its resting layout (stretching with the panel again when open).
    /// </summary>
    private void MorphFooterCard(Windows.Foundation.Size from, bool rail)
    {
        ShapeFooterCard(rail);
        if (!AnimationConfigService.IsEnabled || from.Width <= 0 || from.Height <= 0) return;
        Sidebar.UpdateLayout();
        var to = new Windows.Foundation.Size(FooterCard.ActualWidth, FooterCard.ActualHeight);
        FooterCard.HorizontalAlignment = HorizontalAlignment.Left; // an explicit width must not be centred in a stretched slot
        Helpers.Motion.SpringSize(FooterCard, from, to, () => ShapeFooterCard(RailMode && !(ViewModel.Metrics.SidebarOverlay && ViewModel.IsSidebarOpen)));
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

    /// <summary>For the audit and tests: the footer plate's bounds in window DIPs.</summary>
    internal Windows.Foundation.Rect FooterCardBounds() =>
        FooterCard.TransformToVisual(RootGrid).TransformBounds(new Windows.Foundation.Rect(0, 0, FooterCard.ActualWidth, FooterCard.ActualHeight));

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
