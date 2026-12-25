using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Skalda.UI.WinUI;

/// <summary>
/// Monolithic two-column left shell zone (<see cref="SidebarRoot"/>):
/// Col 0 (48 DIP): permanent vertical <c>LeftActivityRail</c> (Top: Toggle, Search, P2P with active green dot, Templates;
/// Bottom: Trash, Settings, Profile/Avatar) on one tonal capsule (<c>ShellCornerRadius = 10 DIP</c>, 1 DIP tonal rim);
/// Col 1 (*): 100%-height <c>WorkspaceTreePane</c> (Favorites, Workspace tree, Shared over network) with zero top/bottom chrome plates.
/// When the tree collapses, <c>WorkspaceTreePane</c> smoothly folds to 0 DIP while <c>LeftActivityRail</c> stays rock-solid at X = 8..56 DIP.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>
    /// Collapsed left column width: 56 DIP (8 DIP left inset + 48 DIP LeftActivityRail), leaving 8 DIP via the splitter gap to ContentSheet.
    /// </summary>
    public const double RailWidth = Skalda.Core.Theming.CoverGeometry.CollapsedRailWidth;

    /// <summary>Width of the permanent vertical LeftActivityRail (6 + 36 + 6 = 48 DIP).</summary>
    public const double ActivityRailWidth = Skalda.Core.Theming.CoverGeometry.ActivityRailWidth;

    /// <summary>Width of a single-button header/page plate (4 + 36 + 4 = 44 DIP).</summary>
    public const double PlateWidth = Skalda.Core.Theming.CoverGeometry.SidebarPlateWidth;

    /// <summary>The shell's outer and inter-node margin on every edge (ShellOuterGap = 8 DIP).</summary>
    public static double RailInset => OpenInset;

    /// <summary>The open sidebar's left/top/bottom outer inset (ShellOuterGap = 8 DIP).</summary>
    public const double OpenInset = Skalda.Core.Theming.CoverGeometry.ShellOuterGap;

    /// <summary>Horizontal clearance between LeftActivityRail (X = 8..56) and WorkspaceTreePane content.</summary>
    private const double TreePaneLeadingGap = 10;

    private bool? _railState;

    /// <summary>True when <see cref="WorkspaceTreePane"/> is collapsed, leaving only the 48 DIP <see cref="LeftActivityRail"/>.</summary>
    private bool RailMode => !ViewModel.IsSidebarOpen;

    /// <summary>Updates the two-column left zone without ever moving or rearranging buttons on <see cref="LeftActivityRail"/>.</summary>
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

        LeftActivityRail.Width = ActivityRailWidth;
        LeftActivityRail.Padding = new Thickness(Math.Max(0, Skalda.Core.Theming.CoverGeometry.ActivityRailPadding - 1));
        LeftActivityRail.CornerRadius = new CornerRadius(Skalda.Core.Theming.CoverGeometry.ShellCornerRadius);
        LeftActivityRail.BackgroundSizing = BackgroundSizing.InnerBorderEdge;
        LeftActivityRail.Shadow = null;

        if (_railState == rail)
        {
            QueueTitleBarRegions();
            return;
        }
        _railState = rail;

        WorkspaceTreePane.Visibility = rail ? Visibility.Collapsed : Visibility.Visible;
        WorkspaceTreePane.IsHitTestVisible = !rail;
        WorkspaceTreeClipHost.IsHitTestVisible = !rail;

        ToolTipService.SetToolTip(SidebarSearchButton, Skalda.Core.Localization.L.T("shell.searchTip"));
        ToolTipService.SetToolTip(RailP2PButton, Skalda.Core.Localization.L.T("shell.p2pTip"));
        ToolTipService.SetToolTip(TemplatesButton, Skalda.Core.Localization.L.T("tpl.gallery") + " (Ctrl+Shift+N)");
        ToolTipService.SetToolTip(TrashButton, Skalda.Core.Localization.L.T("shell.trash"));
        ToolTipService.SetToolTip(SettingsButton, Skalda.Core.Localization.L.T("shell.settingsTip"));
        QueueTitleBarRegions(force: true);
    }

    private Button[] RailButtons() =>
    [
        SidebarToggleButton,
        SidebarSearchButton,
        RailP2PButton,
        TemplatesButton,
        TrashButton,
        SettingsButton,
        ProfileButton,
    ];

    /// <summary>For the audit and tests: LeftActivityRail bounds in window DIPs.</summary>
    internal Windows.Foundation.Rect ActivityRailBounds() =>
        LeftActivityRail.TransformToVisual(RootGrid).TransformBounds(new Windows.Foundation.Rect(0, 0, LeftActivityRail.ActualWidth, LeftActivityRail.ActualHeight));

    /// <summary>
    /// Strict clip to <see cref="SidebarRoot"/> bounds guarantees tree labels and icons never protrude outside the left zone at any width or animation frame.
    /// </summary>
    private void ClipSidebar(Windows.Foundation.Size size) =>
        SidebarRoot.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, Math.Max(0, size.Width), Math.Max(0, size.Height)) };

    private void WorkspaceTreeClipHost_SizeChanged(object sender, SizeChangedEventArgs e) =>
        WorkspaceTreeClipHost.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, Math.Max(0, e.NewSize.Width), Math.Max(0, e.NewSize.Height)) };

    /// <summary>For the UI tests: the horizontal centres (window DIPs) of LeftActivityRail's vertical axis and of every rail button.</summary>
    internal (double Axis, double[] Plates)? RailCentres()
    {
        try
        {
            double Centre(FrameworkElement e) => e.TransformToVisual(RootGrid).TransformPoint(new Windows.Foundation.Point(e.ActualWidth / 2, 0)).X;
            var railAxis = SidebarRoot.TransformToVisual(RootGrid).TransformPoint(new Windows.Foundation.Point(OpenInset + ActivityRailWidth / 2, 0)).X;
            return (railAxis, [Centre(LeftActivityRail), .. RailButtons().Select(Centre)]);
        }
        catch (ArgumentException) { return null; }
    }

    /// <summary>Refreshes realized tree plates, labels, and row action buttons when theme or Zen sidebar palette switches.</summary>
    private void RefreshTreePlates()
    {
        var dark = IsResolvedDark;
        var fg = _sidebarPalette is { } sp
            ? Helpers.ThemeResolver.ToBrush(sp.PrimaryText)
            : Helpers.ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
        foreach (var tvi in Descendants(PagesTree).OfType<TreeViewItem>())
        {
            EnsureTreeContainerVisible(tvi, animateEntrance: false);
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

    /// <summary>For the UI tests: the left edge (window DIPs) of every button on LeftActivityRail.</summary>
    internal (double Toggle, double[] Rail)? SidebarLeftLine()
    {
        try
        {
            double X(FrameworkElement e) => e.TransformToVisual(RootGrid).TransformPoint(new Windows.Foundation.Point(0, 0)).X;
            return (X(SidebarToggleButton), RailButtons().Select(X).ToArray());
        }
        catch (ArgumentException) { return null; }
    }
}
