using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Skalda.UI.WinUI;

/// <summary>
/// Monolithic two-column left shell zone (<see cref="SidebarRoot"/>):
/// Col 0 (48 DIP): permanent vertical <c>LeftActivityRail</c> (Top: Toggle, Search, P2P with active green dot, Templates;
/// Bottom: Trash, Settings, Profile/Avatar) on one tonal capsule (<c>ShellCornerRadius = 10 DIP</c>, 1 DIP tonal rim);
/// Col 1 (*): 100%-height <c>WorkspaceTreePane</c> (Favorites, Workspace tree, Shared over network) with a single workspace header.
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
        LeftActivityRail.VerticalAlignment = rail ? VerticalAlignment.Stretch : VerticalAlignment.Top;
        LeftActivityRail.Padding = new Thickness(Math.Max(0, Skalda.Core.Theming.CoverGeometry.ActivityRailPadding - 1));
        LeftActivityRail.CornerRadius = new CornerRadius(Skalda.Core.Theming.CoverGeometry.ShellCornerRadius);
        LeftActivityRail.BackgroundSizing = BackgroundSizing.InnerBorderEdge;


        if (_railState == rail)
        {
            QueueTitleBarRegions();
            return;
        }
        _railState = rail;

        WorkspaceTreePane.Visibility = rail ? Visibility.Collapsed : Visibility.Visible;
        WorkspaceTreePane.IsHitTestVisible = !rail;
        WorkspaceTreeClipHost.IsHitTestVisible = !rail;

        if (!_animatingSidebar)
        {
            CollapsedPagesRail.Visibility = rail ? Visibility.Visible : Visibility.Collapsed;
            CollapsedPagesRail.IsHitTestVisible = rail;
            CollapsedPagesRail.Opacity = 1;
            Helpers.Motion.ResetToRest(CollapsedPagesRail);
        }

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

    private void ToolPlate_Loaded(object sender, RoutedEventArgs e) => Helpers.SurfaceDepth.Raise((UIElement)sender, 12);

    private void FloatingPanel_Loaded(object sender, RoutedEventArgs e) => Helpers.SurfaceDepth.Raise((UIElement)sender, 28);

    private void WorkspaceTreeClipHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        VaultSwitcher.Padding = new Thickness(0);
        bool showIcon = e.NewSize.Width >= 212;
        VaultIconColumn.Width = new GridLength(showIcon ? 32 : 8);
        VaultGlyph.Visibility = showIcon ? Visibility.Visible : Visibility.Collapsed;
        WorkspaceTreeClipHost.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, Math.Max(0, e.NewSize.Width), Math.Max(0, e.NewSize.Height)) };
    }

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

    /// <summary>Refreshes realized tree rows, active tactile pills, guide lines, and collapsed emoji rail tiles on theme/accent changes.</summary>
    private void RefreshTreePlates()
    {
        var dark = IsResolvedDark;
        var fg = _sidebarPalette is { } sp
            ? Helpers.ThemeResolver.ToBrush(sp.PrimaryText)
            : Helpers.ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
        var accent = Helpers.ThemeResolver.Brush("AccentFillColorDefaultBrush", dark);
        var divider = Helpers.ThemeResolver.Brush("DividerStrokeColorDefaultBrush", dark);

        foreach (var tvi in Descendants(PagesTree).OfType<TreeViewItem>())
        {
            EnsureTreeContainerVisible(tvi, animateEntrance: false);
            tvi.Background = ClearBrush;
            tvi.BorderBrush = ClearBrush;
            tvi.Foreground = fg;
            var node = tvi.DataContext as Skalda.ViewModels.PageNodeViewModel;
            foreach (var d in Descendants(tvi))
            {
                if (d is Border b)
                {
                    if (b.Name == "ActiveRowPill" && node is not null)
                    {
                        b.Background = Helpers.Bind.ActiveTreeRowBackground(node.IsActive);
                        b.BorderBrush = Helpers.Bind.ActiveTreeRowBorder(node.IsActive);
                        b.BorderThickness = Helpers.Bind.ActiveTreeRowBorderThickness(node.IsActive);
                    }
                    else if (b.Name == "ActiveRowAccentBar")
                    {
                        b.Background = accent;
                    }
                    else if (b.Name == "TreeGuideLine")
                    {
                        b.Background = divider;
                    }
                }
                else if (d is TextBlock tb) tb.Foreground = fg;
                else if (d is Button btn && Helpers.Toolbar.GetKind(btn) is not null)
                {
                    if (_sidebarPalette is not null) Helpers.Toolbar.SetCustomSurface(btn, _sidebarPalette);
                    else Helpers.Toolbar.ClearCustomSurface(btn, dark);
                }
            }
        }
        foreach (var lvi in Descendants(FavoritesList).OfType<ListViewItem>())
        {
            lvi.Foreground = fg;
            foreach (var tb in Descendants(lvi).OfType<TextBlock>()) tb.Foreground = fg;
        }
        RefreshCollapsedPagesRail(dark, fg, accent, divider);
    }

    private void RefreshCollapsedPagesRail(bool dark, Brush fg, Brush accent, Brush divider)
    {
        CollapsedRailTopDivider.Background = divider;
        CollapsedRailBottomDivider.Background = divider;
        if (_sidebarPalette is not null) Helpers.Toolbar.SetCustomSurface(CollapsedRailNewPageButton, _sidebarPalette);
        else Helpers.Toolbar.ClearCustomSurface(CollapsedRailNewPageButton, dark);

        foreach (var btn in Descendants(CollapsedPagesList).OfType<Button>())
        {
            if (_sidebarPalette is not null) Helpers.Toolbar.SetCustomSurface(btn, _sidebarPalette);
            else Helpers.Toolbar.ClearCustomSurface(btn, dark);
            var node = btn.Tag as Skalda.ViewModels.PageNodeViewModel;
            foreach (var d in Descendants(btn))
            {
                if (d is Border b)
                {
                    if (b.Name == "RailTileBacking" && node is not null)
                    {
                        b.Background = Helpers.Bind.CollapsedRailTileBackground(node.IsActive, node.HasActiveDescendant, dark);
                        b.BorderBrush = Helpers.Bind.CollapsedRailTileBorder(node.IsActive, node.HasActiveDescendant, dark);
                    }
                    else if (b.Name == "RailTileAccentBar")
                    {
                        b.Background = accent;
                    }
                }
                else if (d is Microsoft.UI.Xaml.Shapes.Ellipse ell && ell.Name == "RailTileDescendantDot")
                {
                    ell.Fill = accent;
                }
                else if (d is PathIcon pi && pi.Name == "RailTileFallbackIcon")
                {
                    pi.Foreground = fg;
                }
            }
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
