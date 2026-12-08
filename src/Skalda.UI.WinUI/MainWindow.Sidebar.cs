using System.Numerics;
using Skalda.UI.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Skalda.UI.WinUI;

/// <summary>
/// Monolithic 3-row sidebar (<see cref="SidebarRoot"/>):
/// Row 0 (Auto): top plate (<c>SidebarToggleButton</c> + <c>SidebarSearchButton</c>);
/// Row 1 (*): scrollable workspace tree + LAN shared sections (Collapsed in rail mode, keeping Row 1 * as vertical spacer);
/// Row 2 (Auto): footer plate (<c>ProfileButton</c>, <c>TemplatesButton</c>, <c>TrashButton</c>, <c>SettingsButton</c>).
/// In collapsed mode, <see cref="SidebarRoot"/> narrows to a self-contained 52 DIP rail where both plates sit strictly inside
/// [8..52] on the 30 DIP vertical axis with zero floating layers, negative margins, or timer-delayed transforms.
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

    private bool? _railState;

    /// <summary>True when <see cref="SidebarRoot"/> renders in its narrow 52 DIP collapsed rail shape.</summary>
    private bool RailMode => !ViewModel.IsSidebarOpen;

    /// <summary>Lays out the monolithic 3-row <see cref="SidebarRoot"/> symmetrically in expanded or collapsed-rail state.</summary>
    private void ApplySidebarShape()
    {
        var overlayOpen = ViewModel.Metrics.SidebarOverlay && ViewModel.IsSidebarOpen;
        var rail = !ViewModel.IsSidebarOpen;
        SidebarRoot.Padding = overlayOpen
            ? new Thickness(OpenInset, OpenInset, OpenInset, OpenInset)
            : new Thickness(OpenInset, OpenInset, 0, OpenInset);
        SidebarRoot.CornerRadius = overlayOpen
            ? new CornerRadius(0, Skalda.Core.Theming.CoverGeometry.ShellCornerRadius, Skalda.Core.Theming.CoverGeometry.ShellCornerRadius, 0)
            : new CornerRadius(0);

        if (_railState == rail)
        {
            QueueTitleBarRegions();
            return;
        }
        _railState = rail;

        // Row 0 (Auto): Top button group inside SidebarRoot
        SidebarTogglePlate.BorderThickness = new Thickness(0);
        SidebarTogglePlate.BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        SidebarTogglePlate.BackgroundSizing = BackgroundSizing.InnerBorderEdge;
        SidebarTogglePlate.Shadow = null;
        SidebarTogglePlate.Padding = new Thickness(Skalda.Core.Theming.CoverGeometry.ShellPlatePadding);
        SidebarTogglePlate.CornerRadius = new CornerRadius(Skalda.Core.Theming.CoverGeometry.ShellCornerRadius);
        SidebarTogglePlate.Margin = new Thickness(0);

        SidebarTopIcons.ColumnDefinitions.Clear();
        SidebarTopIcons.RowDefinitions.Clear();
        if (rail)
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
            SidebarTogglePlate.HorizontalAlignment = HorizontalAlignment.Center;
            SidebarTogglePlate.VerticalAlignment = VerticalAlignment.Top;
            SidebarTogglePlate.Width = PlateWidth;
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
        }

        // Row 1 (*): Workspace tree + shared sections (Collapsed in rail; Row 1 * preserves the vertical strut!)
        SidebarTreeArea.Visibility = rail ? Visibility.Collapsed : Visibility.Visible;

        // Row 2 (Auto): Bottom button group inside SidebarRoot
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

        ResetFooterGlide();
        ShapeFooterCard(rail);

        ToolTipService.SetToolTip(SidebarSearchButton, Skalda.Core.Localization.L.T("shell.searchTip"));
        QueueTitleBarRegions();
    }

    /// <summary>The footer plate's resting shape: stretched evenly inside SidebarRoot when open; 44 DIP centered column in the 52 DIP rail.</summary>
    private void ShapeFooterCard(bool rail)
    {
        Helpers.Motion.Stop(FooterCard);
        FooterCard.BorderThickness = new Thickness(0);
        FooterCard.BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        FooterCard.BackgroundSizing = BackgroundSizing.InnerBorderEdge;
        FooterCard.Shadow = null;
        FooterCard.Padding = new Thickness(Skalda.Core.Theming.CoverGeometry.ShellPlatePadding);
        FooterCard.CornerRadius = new CornerRadius(Skalda.Core.Theming.CoverGeometry.ShellCornerRadius);
        FooterCard.Width = rail ? PlateWidth : double.NaN;
        FooterCard.Height = double.NaN;
        FooterCard.HorizontalAlignment = rail ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        FooterCard.VerticalAlignment = VerticalAlignment.Bottom;
        FooterCard.Margin = new Thickness(0);
    }

    /// <summary>Stops any transform and puts every footer button strictly inside its layout cell.</summary>
    private void ResetFooterGlide()
    {
        foreach (var b in FooterButtons())
        {
            Helpers.Motion.Stop(b);
            if (b.RenderTransform is TranslateTransform t) { t.X = 0; t.Y = 0; }
        }
    }

    private Button[] FooterButtons() => [ProfileButton, TemplatesButton, TrashButton, SettingsButton];

    /// <summary>For the audit and tests: the footer plate's bounds in window DIPs.</summary>
    internal Windows.Foundation.Rect FooterCardBounds() =>
        FooterCard.TransformToVisual(RootGrid).TransformBounds(new Windows.Foundation.Rect(0, 0, FooterCard.ActualWidth, FooterCard.ActualHeight));

    /// <summary>
    /// Nothing of the sidebar shows outside <see cref="SidebarRoot"/>: a strict clip to its own bounds guarantees
    /// top/bottom buttons and tree items never protrude outside the rail or panel at any width or animation frame.
    /// </summary>
    private void ClipSidebar(Windows.Foundation.Size size) =>
        SidebarRoot.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, Math.Max(0, size.Width), Math.Max(0, size.Height)) };

    /// <summary>For the UI tests: the horizontal centres (window DIPs) of the rail's axis and of its plates.</summary>
    internal (double Axis, double[] Plates)? RailCentres()
    {
        try
        {
            double Centre(FrameworkElement e) => e.TransformToVisual(RootGrid).TransformPoint(new Windows.Foundation.Point(e.ActualWidth / 2, 0)).X;
            var railAxis = SidebarRoot.TransformToVisual(RootGrid).TransformPoint(new Windows.Foundation.Point(OpenInset + PlateWidth / 2, 0)).X;
            return (railAxis, [Centre(SidebarTogglePlate), Centre(SidebarSearchButton), Centre(FooterCard)]);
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
