using System.Numerics;
using Kerno.UI.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Kerno.UI.WinUI;

/// <summary>
/// The sidebar's two shapes. Open: search, favorites, the page tree ("Workspace") and, at the bottom, four equal 36×36 buttons in one
/// row — the avatar (account switcher), Templates, Trash, Settings. Closed (and always in the compact layout, where the open sidebar
/// floats over the page): a 56 DIP rail with the search magnifier and the same four buttons in a column.
/// <para>
/// Open, everything starts on one vertical line: the left edge of the sidebar button's plate in the title strip (8 DIP from the window
/// edge); the search field, the tree's plates and the footer plate share that X. In the rail every plate (the sidebar button's, the
/// search magnifier, the footer column) is 44 DIP wide and centred on the rail's axis, 6 DIP from each side.
/// </para>
/// <para>
/// The four buttons glide between the row and the column on a spring (<see cref="Helpers.Motion.SpringFrom"/>: a XAML render
/// transform, so the area that takes the click moves together with the pixels on every frame).
/// </para>
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>
    /// The rail: 56 DIP, with every plate (44 DIP: a 36 DIP button, 3 DIP padding, 1 DIP stroke) centred on its axis — 6 DIP on each
    /// side, to the pixel.
    /// </summary>
    public const double RailWidth = 56;

    /// <summary>The width of every sidebar plate around a 36 DIP button: 36 + 2 × 3 padding + 2 × 1 stroke.</summary>
    public const double PlateWidth = 44;

    /// <summary>The rail's margin on each side of a plate.</summary>
    public static double RailInset => (RailWidth - PlateWidth) / 2;

    /// <summary>The open sidebar's left line (the sidebar button's plate, the search field, the tree's plates and the footer plate).</summary>
    public const double OpenInset = 8;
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

        // rail: everything on the rail's vertical axis (equal margins on both sides); open: everything on the 8 DIP left line
        Sidebar.Padding = rail ? new Thickness(RailInset, 0, RailInset, 8) : new Thickness(OpenInset, 0, 0, 8);
        SidebarTogglePlate.Margin = new Thickness(rail ? RailInset : OpenInset, 0, 0, 0);
        SidebarTreeArea.Visibility = rail ? Visibility.Collapsed : Visibility.Visible;
        SidebarSearchLabel.Visibility = rail ? Visibility.Collapsed : Visibility.Visible;
        SidebarSearchShortcut.Visibility = rail ? Visibility.Collapsed : Visibility.Visible;
        SidebarSearchContent.ColumnSpacing = rail ? 0 : 8;
        SidebarSearchContent.HorizontalAlignment = rail ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        SidebarSearchButton.HorizontalAlignment = rail ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        SidebarSearchButton.HorizontalContentAlignment = rail ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        SidebarSearchButton.Width = rail ? PlateWidth : double.NaN;
        SidebarSearchButton.Padding = rail ? new Thickness(0) : new Thickness(10, 0, 10, 0);
        SidebarSearchButton.Margin = rail ? new Thickness(0, 0, 0, 4) : new Thickness(0, 0, 4, 4);

        // row of four evenly spaced buttons ↔ vertical rail column of four; reset column/row definitions cleanly per mode
        FooterIcons.ColumnDefinitions.Clear();
        FooterIcons.RowDefinitions.Clear();
        var buttons = FooterButtons();
        if (rail)
        {
            FooterIcons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            for (var i = 0; i < buttons.Length; i++)
                FooterIcons.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        else
        {
            FooterIcons.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (var i = 0; i < buttons.Length; i++)
                FooterIcons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }
        FooterIcons.HorizontalAlignment = rail ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        FooterIcons.RowSpacing = rail ? 4 : 0;
        FooterIcons.ColumnSpacing = rail ? 0 : 4;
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
        FooterCard.HorizontalAlignment = rail ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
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

        // an explicit width in the rail is centred like the resting plate; open, it grows from the left line
        FooterCard.HorizontalAlignment = rail ? HorizontalAlignment.Center : HorizontalAlignment.Left;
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

    /// <summary>
    /// Nothing of the sidebar shows outside its column: a clip to its own bounds (the tree, its scroll bar and long titles never stick out
    /// of the rail while it narrows).
    /// </summary>
    private void ClipSidebar(Windows.Foundation.Size size) =>
        Sidebar.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, Math.Max(0, size.Width), Math.Max(0, size.Height + 1)) };

    /// <summary>For the UI tests: the horizontal centres (window DIPs) of the rail's axis and of its plates.</summary>
    internal (double Axis, double[] Plates)? RailCentres()
    {
        try
        {
            double Centre(FrameworkElement e) => e.TransformToVisual(RootGrid).TransformPoint(new Windows.Foundation.Point(e.ActualWidth / 2, 0)).X;
            return (Centre(Sidebar), [Centre(SidebarTogglePlate), Centre(SidebarSearchButton), Centre(FooterCard)]);
        }
        catch (ArgumentException) { return null; }
    }

    /// <summary>Refreshes realized tree plates when the window's theme switches at runtime.</summary>
    private void RefreshTreePlates()
    {
        foreach (var tvi in Descendants(PagesTree).OfType<TreeViewItem>())
        {
            if (tvi.DataContext is not Kerno.ViewModels.PageNodeViewModel node) continue;
            tvi.Background = Helpers.Bind.GroupBrush(node.GroupPosition);
            tvi.BorderBrush = Helpers.Bind.GroupStroke(node.GroupPosition);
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
