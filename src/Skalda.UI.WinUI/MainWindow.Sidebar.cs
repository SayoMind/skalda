using System.Numerics;
using Skalda.UI.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Skalda.UI.WinUI;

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
    /// The rail: 52 DIP (8 DIP left inset + 44 DIP plate), leaving 8 DIP via the splitter gap on the right to ContentSheet.
    /// </summary>
    public const double RailWidth = Skalda.Core.Theming.CoverGeometry.CollapsedRailWidth;

    /// <summary>The width of every sidebar plate around a 36 DIP button: 36 + 2 × 4 padding (0 stroke).</summary>
    public const double PlateWidth = Skalda.Core.Theming.CoverGeometry.SidebarPlateWidth;

    /// <summary>The shell's outer and inter-node margin on every edge (ShellOuterGap = 8 DIP).</summary>
    public static double RailInset => OpenInset;

    /// <summary>The open sidebar's left/right/bottom outer inset (ShellOuterGap = 8 DIP).</summary>
    public const double OpenInset = Skalda.Core.Theming.CoverGeometry.ShellOuterGap;
    private (bool PanelRail, bool TopRail)? _railState;

    /// <summary>True when the docked column shows the rail (sidebar closed, or the compact layout where the open sidebar floats).</summary>
    private bool RailMode => !ViewModel.IsSidebarOpen || ViewModel.Metrics.SidebarOverlay;

    /// <summary>Lays the top control plate (toggle + search) and docked/rail sidebar out symmetrically.</summary>
    private void ApplySidebarShape()
    {
        var overlayOpen = ViewModel.Metrics.SidebarOverlay && ViewModel.IsSidebarOpen;
        var panelRail = !ViewModel.IsSidebarOpen && !overlayOpen;
        var topRail = !ViewModel.IsSidebarOpen || ViewModel.Metrics.SidebarOverlay;
        if (_railState == (panelRail, topRail)) return;
        var animate = _railState is not null;
        var prevPanelRail = _railState?.PanelRail;
        _railState = (panelRail, topRail);

        // Top plate: stretched across [8 .. SidebarWidth] when expanded (8 DIP from window left and 8 DIP to ContentSheet);
        // left-aligned 44 DIP vertical stack at [8 .. 52] in the 52 DIP collapsed rail (8 DIP from both sides).
        Grid.SetRowSpan(SidebarTogglePlate, topRail ? 2 : 1);
        Canvas.SetZIndex(SidebarTogglePlate, topRail ? 11 : 1);
        SidebarTogglePlate.BorderThickness = new Thickness(0);
        SidebarTogglePlate.BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        SidebarTogglePlate.BackgroundSizing = BackgroundSizing.InnerBorderEdge;
        SidebarTogglePlate.Padding = new Thickness(4);
        SidebarTopIcons.ColumnDefinitions.Clear();
        SidebarTopIcons.RowDefinitions.Clear();
        if (topRail)
        {
            SidebarTopIcons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            SidebarTopIcons.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            SidebarTopIcons.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            SidebarTopIcons.ColumnSpacing = 0;
            SidebarTopIcons.RowSpacing = 4;
            Grid.SetRow(SidebarToggleButton, 0);
            Grid.SetColumn(SidebarToggleButton, 0);
            Grid.SetRow(SidebarSearchButton, 1);
            Grid.SetColumn(SidebarSearchButton, 0);
            SidebarTogglePlate.HorizontalAlignment = HorizontalAlignment.Left;
            SidebarTogglePlate.VerticalAlignment = VerticalAlignment.Top;
            SidebarTogglePlate.Width = PlateWidth;
            SidebarTogglePlate.Margin = new Thickness(OpenInset, OpenInset, 0, 0);
        }
        else
        {
            SidebarTopIcons.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            SidebarTopIcons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            SidebarTopIcons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            SidebarTopIcons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            SidebarTopIcons.ColumnSpacing = 0;
            SidebarTopIcons.RowSpacing = 0;
            Grid.SetRow(SidebarToggleButton, 0);
            Grid.SetColumn(SidebarToggleButton, 0);
            Grid.SetRow(SidebarSearchButton, 0);
            Grid.SetColumn(SidebarSearchButton, 2);
            SidebarTogglePlate.HorizontalAlignment = HorizontalAlignment.Stretch;
            SidebarTogglePlate.VerticalAlignment = VerticalAlignment.Top;
            SidebarTogglePlate.Width = double.NaN;
            SidebarTogglePlate.Margin = new Thickness(OpenInset, OpenInset, 0, 0);
        }

        // Docked / floating sidebar content: left inset = ShellOuterGap (8), right padding 0 so Splitter provides exact 8 DIP to ContentSheet
        SidebarTopSpacer.Height = topRail ? 40 : 0;
        Sidebar.Padding = panelRail
            ? new Thickness(OpenInset, 0, 0, OpenInset)
            : new Thickness(OpenInset, 4, overlayOpen ? OpenInset : 0, OpenInset);
        SidebarTreeArea.Visibility = panelRail ? Visibility.Collapsed : Visibility.Visible;

        if (prevPanelRail != panelRail || !animate)
        {
            var before = animate ? FooterIconPositions() : null;
            var cardBefore = new Windows.Foundation.Size(FooterCard.ActualWidth, FooterCard.ActualHeight);

            FooterIcons.ColumnDefinitions.Clear();
            FooterIcons.RowDefinitions.Clear();
            var buttons = FooterButtons();
            if (panelRail)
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
            FooterIcons.HorizontalAlignment = panelRail ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            FooterIcons.RowSpacing = panelRail ? 4 : 0;
            FooterIcons.ColumnSpacing = panelRail ? 0 : 4;
            for (var i = 0; i < buttons.Length; i++)
            {
                Grid.SetRow(buttons[i], panelRail ? i : 0);
                Grid.SetColumn(buttons[i], panelRail ? 0 : i);
            }

            if (before is not null && !ViewModel.Metrics.SidebarOverlay)
            {
                GlideFooterIcons(before);
                MorphFooterCard(cardBefore, panelRail);
            }
            else
            {
                ResetFooterGlide();
                ShapeFooterCard(panelRail);
            }
        }

        ToolTipService.SetToolTip(SidebarSearchButton, Skalda.Core.Localization.L.T("shell.searchTip"));
        QueueTitleBarRegions();
    }

    /// <summary>The plate's resting shape: stretched evenly inside sidebar padding when open; exact 44 DIP centered column in the 56 DIP rail.</summary>
    private void ShapeFooterCard(bool rail)
    {
        Helpers.Motion.Stop(FooterCard);
        FooterCard.BorderThickness = new Thickness(0);
        FooterCard.BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        FooterCard.BackgroundSizing = BackgroundSizing.InnerBorderEdge;
        FooterCard.Shadow = null;
        FooterCard.Padding = new Thickness(4);
        FooterCard.Width = rail ? PlateWidth : double.NaN;
        FooterCard.Height = double.NaN;
        FooterCard.HorizontalAlignment = rail ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        FooterCard.Margin = new Thickness(0, 8, 0, 0);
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

    /// <summary>Refreshes realized tree plates, labels, and row action buttons when theme or Zen sidebar palette switches.</summary>
    private void RefreshTreePlates()
    {
        var dark = RootGrid.ActualTheme == ElementTheme.Dark;
        var fg = _sidebarPalette is { } sp
            ? Helpers.ThemeResolver.ToBrush(sp.PrimaryText)
            : Helpers.ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
        foreach (var tvi in Descendants(PagesTree).OfType<TreeViewItem>())
        {
            if (tvi.DataContext is Skalda.ViewModels.PageNodeViewModel node)
            {
                tvi.Background = Helpers.Bind.GroupBrush(node.GroupPosition);
                tvi.BorderBrush = Helpers.Bind.GroupStroke(node.GroupPosition);
            }
            tvi.Foreground = fg;
            foreach (var d in Descendants(tvi))
            {
                if (d is TextBlock tb) tb.Foreground = fg;
                else if (d is Button b && Helpers.Toolbar.GetKind(b) is not null)
                {
                    if (_sidebarPalette is not null) Helpers.Toolbar.SetCustomSurface(b, _sidebarPalette);
                    else Helpers.Toolbar.ClearCustomSurface(b, dark);
                }
            }
        }
        foreach (var lvi in Descendants(FavoritesList).OfType<ListViewItem>())
        {
            lvi.Foreground = fg;
            foreach (var tb in Descendants(lvi).OfType<TextBlock>()) tb.Foreground = fg;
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
