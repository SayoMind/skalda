using Skalda.ViewModels.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Skalda.UI.WinUI.Views;

/// <summary>The settings hub overlay. Logic lives in <see cref="SettingsViewModel"/>; this class keeps the menu, language picker, and Concept A theme in sync.</summary>
public sealed partial class SettingsView : UserControl
{
    private const double NarrowBelow = 760;
    public const double PanelWidth = 1020, PanelHeight = 730;
    private bool _syncing;

    public SettingsView()
    {
        InitializeComponent();
        Loaded += (_, _) => RefreshTheme();
        ActualThemeChanged += (_, _) => RefreshTheme();
        Helpers.SurfaceDepth.Raise(Panel, 28);
        NavList.ContainerContentChanging += (_, e) => ApplyNavContainerPalette(e.ItemContainer);
    }

    public static readonly DependencyProperty VmProperty = DependencyProperty.Register(
        nameof(Vm), typeof(SettingsViewModel), typeof(SettingsView), new PropertyMetadata(null, (d, _) => ((SettingsView)d).OnVmChanged()));

    public SettingsViewModel Vm
    {
        get => (SettingsViewModel)GetValue(VmProperty);
        set => SetValue(VmProperty, value);
    }

    /// <summary>
    /// The left menu is chrome: it gets the window popup material while the right content sheet stays opaque Concept A.
    /// </summary>
    public void SetNavBackground(
        Microsoft.UI.Xaml.Media.Brush brush,
        bool? isDarkOverride = null)
    {
        NavPane.Background = brush;
        RefreshTheme(isDarkOverride);
    }

    /// <summary>Synchronizes the entire settings overlay tree with the live Concept A Light/Dark theme and active accent.</summary>
    public void RefreshTheme(bool? isDarkOverride = null)
    {
        var dark = isDarkOverride ?? Helpers.ThemeResolver.IsEffectiveDark(this);
        var target = dark ? ElementTheme.Dark : ElementTheme.Light;
        if (RequestedTheme != target) RequestedTheme = target;
        if (Panel.RequestedTheme != target) Panel.RequestedTheme = target;
        if (CategoryContent.RequestedTheme != target) CategoryContent.RequestedTheme = target;

        var primary = Helpers.ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
        var secondary = Helpers.ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);
        Foreground = primary;
        SectionTitle.Foreground = primary;
        NavCombo.Foreground = primary;
        Scrim.Background = Helpers.ThemeResolver.Brush("SmokeFillColorDefaultBrush", dark);
        Panel.Background = Helpers.ThemeResolver.Brush("SkaldaSettingsContentBackground", dark);
        Panel.BorderBrush = Helpers.ThemeResolver.Brush("SurfaceStrokeColorDefaultBrush", dark);
        StorageStatusCard.Background = Helpers.ThemeResolver.Brush("CardBackgroundFillColorDefaultBrush", dark);
        StorageStatusCard.BorderBrush = Helpers.ThemeResolver.Brush("CardStrokeColorDefaultBrush", dark);
        AnimationPreview.Background = Helpers.ThemeResolver.Brush("CardBackgroundFillColorDefaultBrush", dark);
        AnimationPreview.BorderBrush = Helpers.ThemeResolver.Brush("CardStrokeColorDefaultBrush", dark);
        AnimationPreviewPill.Background = Helpers.ThemeResolver.Brush("AccentFillColorDefaultBrush", dark);

        Helpers.Toolbar.RefreshTheme(SettingsCloseButton, dark);
        RefreshControlsInSubtree(CategoryContent, dark, primary, secondary);
        ApplyNavPalette(dark);
        RefreshAccentTiles(dark);
        RefreshAppIconTiles(dark);
        Helpers.ThemeResolver.RefreshAccentInSubtree(this, dark);
        AccountsHost.RefreshTheme();
    }

    private void ApplyNavPalette(bool? darkOverride = null)
    {
        var dark = darkOverride ?? Helpers.ThemeResolver.IsEffectiveDark(this);
        var fg = Helpers.ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
        NavPane.RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
        NavList.Foreground = fg;
        foreach (var item in NavList.Items)
            if (NavList.ContainerFromItem(item) is ListViewItem lvi) ApplyNavContainerPalette(lvi);
    }

    private void ApplyNavContainerPalette(Microsoft.UI.Xaml.Controls.Primitives.SelectorItem? container)
    {
        if (container is null) return;
        var dark = Helpers.ThemeResolver.IsEffectiveDark(this);
        var fg = Helpers.ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
        container.Foreground = fg;
        foreach (var d in Descendants(container))
        {
            if (d is TextBlock tb) tb.Foreground = fg;
            else if (d is PathIcon pi) pi.Foreground = fg;
        }
    }

    private static void RefreshControlsInSubtree(
        DependencyObject root,
        bool dark,
        Microsoft.UI.Xaml.Media.Brush primary,
        Microsoft.UI.Xaml.Media.Brush secondary)
    {
        var target = dark ? ElementTheme.Dark : ElementTheme.Light;
        foreach (var d in Descendants(root))
        {
            switch (d)
            {
                case Button b when Helpers.Toolbar.GetKind(b) is not null:
                    Helpers.Toolbar.RefreshTheme(b, dark);
                    break;
                case Button b when ReferenceEquals(b.Style, Application.Current.Resources["AccentButtonStyle"]):
                    b.ClearValue(Control.BackgroundProperty);
                    b.ClearValue(Control.ForegroundProperty);
                    b.ClearValue(Control.BorderBrushProperty);
                    Helpers.Toolbar.ApplyAccentContrast(b);
                    break;
                case ToggleSwitch ts:
                    ts.Foreground = primary;
                    break;
                case ComboBox cb:
                    cb.RequestedTheme = target;
                    cb.Foreground = primary;
                    break;
                case TextBox tb:
                    tb.RequestedTheme = target;
                    tb.Foreground = primary;
                    tb.Resources["TextControlForeground"] = Helpers.ThemeResolver.CloneBrush(primary);
                    tb.Resources["TextControlForegroundPointerOver"] = Helpers.ThemeResolver.CloneBrush(primary);
                    tb.Resources["TextControlForegroundFocused"] = Helpers.ThemeResolver.CloneBrush(primary);
                    tb.Resources["TextControlPlaceholderForeground"] = Helpers.ThemeResolver.CloneBrush(secondary);
                    break;
                case PasswordBox pb:
                    pb.RequestedTheme = target;
                    pb.Foreground = primary;
                    break;
                case NumberBox nb:
                    nb.RequestedTheme = target;
                    nb.Foreground = primary;
                    break;
                case SettingsCard sc:
                    sc.HasCustomSurface = false;
                    sc.RequestedTheme = target;
                    sc.Background = Helpers.ThemeResolver.Brush("CardBackgroundFillColorDefaultBrush", dark);
                    sc.BorderBrush = Helpers.ThemeResolver.Brush("CardStrokeColorDefaultBrush", dark);
                    sc.TitleElement.Foreground = primary;
                    sc.DescriptionElement.Foreground = secondary;
                    sc.IconElement.Foreground = primary;
                    sc.SeparatorElement.Background = Helpers.ThemeResolver.Brush("DividerStrokeColorDefaultBrush", dark);
                    break;
                case Helpers.CardGrid cg:
                    cg.RequestedTheme = target;
                    cg.Background = Helpers.ThemeResolver.Brush("CardBackgroundFillColorDefaultBrush", dark);
                    cg.BorderBrush = Helpers.ThemeResolver.Brush("CardStrokeColorDefaultBrush", dark);
                    break;
                case Expander exp:
                    exp.RequestedTheme = target;
                    exp.Foreground = primary;
                    exp.Background = Helpers.ThemeResolver.Brush("CardBackgroundFillColorDefaultBrush", dark);
                    exp.BorderBrush = Helpers.ThemeResolver.Brush("CardStrokeColorDefaultBrush", dark);
                    break;
            }
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        var n = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < n; i++)
        {
            var c = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            yield return c;
            foreach (var nested in Descendants(c)) yield return nested;
        }
    }

    /// <summary>The dialog panel inside the scrim: <see cref="Helpers.Motion.Overlay"/> plays the overlay preset on it.</summary>
    public FrameworkElement PanelElement => Panel;

    private void AccentTile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id } && Vm is not null)
        {
            Vm.SelectAccentThemeCommand.Execute(id);
            RefreshTheme();
        }
    }

    private void CustomAccentApply_Click(object sender, RoutedEventArgs e) => ApplyCustomAccentFromBox();

    private void CustomAccentHexBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter)
        {
            ApplyCustomAccentFromBox();
            e.Handled = true;
        }
    }

    private void ApplyCustomAccentFromBox()
    {
        if (Vm is null || CustomAccentHexBox is null) return;
        if (Vm.TryApplyCustomAccentHex(CustomAccentHexBox.Text))
            RefreshTheme();
    }

    private (Button Tile, Border Swatch, string Id)[] AccentTiles() =>
    [
        (AccentTileCranberry, AccentSwatchCranberry, "cranberry"),
        (AccentTileRowan, AccentSwatchRowan, "rowan"),
        (AccentTileOchre, AccentSwatchOchre, "ochre"),
        (AccentTileMoss, AccentSwatchMoss, "moss"),
        (AccentTileLadoga, AccentSwatchLadoga, "ladoga"),
        (AccentTileSlate, AccentSwatchSlate, "slate"),
        (AccentTilePlum, AccentSwatchPlum, "plum"),
        (AccentTileEspresso, AccentSwatchEspresso, "espresso"),
    ];

    private void RefreshAccentTiles(bool? darkOverride = null)
    {
        if (AccentTileCranberry is null) return;
        var dark = darkOverride ?? Helpers.ThemeResolver.IsEffectiveDark(this);
        var activeId = Skalda.Core.Theming.ConceptATokens.NormalizeAccentId(Vm?.AccentTheme);
        var tokens = Skalda.Core.Theming.ConceptATokens.ForTheme(dark);
        var cardSurface = tokens.ElevatedCard;
        var idleBgRgb = tokens.RecessedWell;
        var idleBorderRgb = Skalda.Core.Theming.ColorSpace.Mix(cardSurface, Skalda.Core.Theming.AdaptiveContrastEngine.SelectBestInk([cardSurface]), 0.16);
        var idleTextRgb = Skalda.Core.Theming.AdaptiveContrastEngine.SelectBestInk([idleBgRgb], Skalda.Core.Theming.Wcag.AaNormalText);
        var idleBg = Helpers.ThemeResolver.ToBrush(idleBgRgb);
        var idleHoverBg = Helpers.ThemeResolver.ToBrush(Skalda.Core.Theming.ColorSpace.Mix(idleBgRgb, idleTextRgb, 0.06));
        var idleBorder = Helpers.ThemeResolver.ToBrush(idleBorderRgb);
        var idleFg = Helpers.ThemeResolver.ToBrush(idleTextRgb);

        foreach (var (tile, swatch, id) in AccentTiles())
        {
            if (tile is null) continue;
            var stops = Skalda.Core.Theming.ConceptATokens.ResolveAccentStops(id, dark);
            if (swatch is not null) swatch.Background = Helpers.ThemeResolver.ToBrush(stops.Fill);

            var isActive = string.Equals(activeId, id, StringComparison.OrdinalIgnoreCase);
            var accentRgb = Skalda.Core.Theming.AdaptiveContrastEngine.AdaptAccentForContrast(stops.Fill, cardSurface, Skalda.Core.Theming.Wcag.AaUiComponent);
            var activeBgRgb = Skalda.Core.Theming.ColorSpace.Mix(cardSurface, accentRgb, dark ? 0.18 : 0.12);
            var activeTextRgb = Skalda.Core.Theming.AdaptiveContrastEngine.SelectBestInk([activeBgRgb], Skalda.Core.Theming.Wcag.AaNormalText);
            var bg = isActive ? Helpers.ThemeResolver.ToBrush(activeBgRgb) : idleBg;
            var hoverBg = isActive ? Helpers.ThemeResolver.ToBrush(Skalda.Core.Theming.ColorSpace.Mix(activeBgRgb, accentRgb, 0.08)) : idleHoverBg;
            var border = isActive ? Helpers.ThemeResolver.ToBrush(accentRgb) : idleBorder;
            var hoverBorder = isActive ? Helpers.ThemeResolver.ToBrush(accentRgb) : Helpers.ThemeResolver.ToBrush(Skalda.Core.Theming.ColorSpace.Mix(idleBorderRgb, accentRgb, 0.45));
            var fg = isActive ? Helpers.ThemeResolver.ToBrush(activeTextRgb) : idleFg;

            tile.Background = bg;
            tile.BorderBrush = border;
            tile.BorderThickness = new Thickness(isActive ? 2 : 1);
            tile.Foreground = fg;
            tile.FocusVisualPrimaryBrush = Helpers.ThemeResolver.CloneBrush(border);
            tile.FocusVisualPrimaryThickness = new Thickness(0);
            tile.Resources["ButtonBackground"] = Helpers.ThemeResolver.CloneBrush(bg);
            tile.Resources["ButtonBackgroundPointerOver"] = Helpers.ThemeResolver.CloneBrush(hoverBg);
            tile.Resources["ButtonBackgroundPressed"] = Helpers.ThemeResolver.CloneBrush(hoverBg);
            tile.Resources["ButtonBorderBrush"] = Helpers.ThemeResolver.CloneBrush(border);
            tile.Resources["ButtonBorderBrushPointerOver"] = Helpers.ThemeResolver.CloneBrush(hoverBorder);
            tile.Resources["ButtonBorderBrushPressed"] = Helpers.ThemeResolver.CloneBrush(border);
            tile.Resources["ButtonForeground"] = Helpers.ThemeResolver.CloneBrush(fg);
            tile.Resources["ButtonForegroundPointerOver"] = Helpers.ThemeResolver.CloneBrush(fg);
            tile.Resources["ButtonForegroundPressed"] = Helpers.ThemeResolver.CloneBrush(fg);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(tile, isActive ? "selected" : "");
            foreach (var d in Descendants(tile))
                if (d is TextBlock tb) tb.Foreground = fg;
        }

        var currentStops = Skalda.Core.Theming.ConceptATokens.ResolveAccentStops(activeId, dark);
        if (CustomAccentSwatch is not null)
            CustomAccentSwatch.Background = Helpers.ThemeResolver.ToBrush(currentStops.Fill);
        if (CustomAccentHexBox is not null && CustomAccentHexBox.FocusState == FocusState.Unfocused)
            CustomAccentHexBox.Text = Vm?.CustomAccentHex ?? "";
    }

    private void AppIconTile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id } && Vm is not null)
        {
            Vm.SelectAppIconThemeCommand.Execute(id);
            RefreshAppIconTiles();
        }
    }

    private Button[] AppIconTiles() =>
    [
        AppIconTilePaper,
        AppIconTileWalnut,
        AppIconTileCranberry,
        AppIconTileOchre,
        AppIconTileMoss,
        AppIconTileSlate,
    ];

    private void RefreshAppIconTiles(bool? darkOverride = null)
    {
        if (AppIconTilePaper is null) return;
        var dark = darkOverride ?? Helpers.ThemeResolver.IsEffectiveDark(this);
        var activeId = Skalda.Core.Theming.AppIconThemes.Normalize(Vm?.AppIconTheme);
        var tokens = Skalda.Core.Theming.ConceptATokens.ForTheme(dark);

        var cardSurface = tokens.ElevatedCard;
        var defaultAccent = Helpers.ThemeResolver.ActiveAccentFill(dark);
        var accentRgb = Skalda.Core.Theming.AdaptiveContrastEngine.AdaptAccentForContrast(defaultAccent, cardSurface, Skalda.Core.Theming.Wcag.AaUiComponent);
        var activeBgRgb = Skalda.Core.Theming.ColorSpace.Mix(cardSurface, accentRgb, dark ? 0.16 : 0.11);
        var idleBgRgb = tokens.RecessedWell;
        var idleBorderRgb = Skalda.Core.Theming.ColorSpace.Mix(cardSurface, Skalda.Core.Theming.AdaptiveContrastEngine.SelectBestInk([cardSurface]), 0.16);
        var hoverIdleBorderRgb = Skalda.Core.Theming.ColorSpace.Mix(idleBorderRgb, accentRgb, 0.45);

        var activeTextRgb = Skalda.Core.Theming.AdaptiveContrastEngine.SelectBestInk([activeBgRgb], Skalda.Core.Theming.Wcag.AaNormalText);
        var idleTextRgb = Skalda.Core.Theming.AdaptiveContrastEngine.SelectBestInk([idleBgRgb], Skalda.Core.Theming.Wcag.AaNormalText);

        var activeBg = Helpers.ThemeResolver.ToBrush(activeBgRgb);
        var activeHoverBg = Helpers.ThemeResolver.ToBrush(Skalda.Core.Theming.ColorSpace.Mix(activeBgRgb, accentRgb, 0.08));
        var activeBorder = Helpers.ThemeResolver.ToBrush(accentRgb);
        var activeFg = Helpers.ThemeResolver.ToBrush(activeTextRgb);

        var idleBg = Helpers.ThemeResolver.ToBrush(idleBgRgb);
        var idleHoverBg = Helpers.ThemeResolver.ToBrush(Skalda.Core.Theming.ColorSpace.Mix(idleBgRgb, idleTextRgb, 0.06));
        var idleBorder = Helpers.ThemeResolver.ToBrush(idleBorderRgb);
        var hoverIdleBorder = Helpers.ThemeResolver.ToBrush(hoverIdleBorderRgb);
        var idleFg = Helpers.ThemeResolver.ToBrush(idleTextRgb);

        if (AppIconHintText is not null)
            AppIconHintText.Foreground = Helpers.ThemeResolver.ToBrush(tokens.InkSecondary);

        foreach (var tile in AppIconTiles())
        {
            if (tile is null) continue;
            var isActive = string.Equals(tile.Tag as string, activeId, StringComparison.OrdinalIgnoreCase);
            var bg = isActive ? activeBg : idleBg;
            var hoverBg = isActive ? activeHoverBg : idleHoverBg;
            var border = isActive ? activeBorder : idleBorder;
            var hoverBorder = isActive ? activeBorder : hoverIdleBorder;
            var fg = isActive ? activeFg : idleFg;

            tile.Background = bg;
            tile.BorderBrush = border;
            tile.BorderThickness = new Thickness(isActive ? 2 : 1);
            tile.Foreground = fg;
            tile.FocusVisualPrimaryBrush = Helpers.ThemeResolver.CloneBrush(border);
            tile.FocusVisualPrimaryThickness = new Thickness(0);
            tile.Resources["ButtonBackground"] = Helpers.ThemeResolver.CloneBrush(bg);
            tile.Resources["ButtonBackgroundPointerOver"] = Helpers.ThemeResolver.CloneBrush(hoverBg);
            tile.Resources["ButtonBackgroundPressed"] = Helpers.ThemeResolver.CloneBrush(hoverBg);
            tile.Resources["ButtonBorderBrush"] = Helpers.ThemeResolver.CloneBrush(border);
            tile.Resources["ButtonBorderBrushPointerOver"] = Helpers.ThemeResolver.CloneBrush(hoverBorder);
            tile.Resources["ButtonBorderBrushPressed"] = Helpers.ThemeResolver.CloneBrush(activeBorder);
            tile.Resources["ButtonForeground"] = Helpers.ThemeResolver.CloneBrush(fg);
            tile.Resources["ButtonForegroundPointerOver"] = Helpers.ThemeResolver.CloneBrush(fg);
            tile.Resources["ButtonForegroundPressed"] = Helpers.ThemeResolver.CloneBrush(fg);
            foreach (var d in Descendants(tile))
                if (d is TextBlock tb) tb.Foreground = fg;
        }
    }

    private void OnVmChanged()
    {
        if (Vm is null) return;
        Bindings.Update();
        AccountsHost.Attach(Vm.Main.Identity);
        Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SettingsViewModel.SelectedTitle) or nameof(SettingsViewModel.SelectedCategory) or nameof(SettingsViewModel.SelectedLanguageOption) or "") SyncSelection();
            if (e.PropertyName is nameof(SettingsViewModel.AppIconTheme) or "") RefreshAppIconTiles();
            if (e.PropertyName is nameof(SettingsViewModel.AccentTheme) or "") RefreshAccentTiles();
            if (e.PropertyName == nameof(SettingsViewModel.SelectedCategory))
            {
                Helpers.Motion.ResetToRest(CategoryContent);
                if (CategoryContent.RenderTransform is Microsoft.UI.Xaml.Media.TranslateTransform tt) { tt.X = 0; tt.Y = 0; }
                Helpers.Motion.ContentSwitch(CategoryContent);
            }
        };

        SyncSelection();
        RefreshAccentTiles();
        RefreshAppIconTiles();
    }

    private void SyncSelection()
    {
        if (Vm is null) return;
        _syncing = true;
        try
        {
            NavList.SelectedItem = Vm.SelectedCategory;
            NavCombo.SelectedItem = Vm.SelectedCategory;
            if (LanguageCombo is not null)
                LanguageCombo.SelectedItem = Vm.SelectedLanguageOption;
        }
        finally { _syncing = false; }
    }

    private void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_syncing && NavList.SelectedItem is SettingsCategory c) Vm.SelectCategoryCommand.Execute(c);
    }

    private void NavCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_syncing && NavCombo.SelectedItem is SettingsCategory c) Vm.SelectCategoryCommand.Execute(c);
    }

    private void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_syncing && LanguageCombo.SelectedItem is LanguageOption o && !o.IsSelected)
            Vm.SelectLanguageCommand.Execute(o.Tag);
    }

    private void RecentVault_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string path }) Vm.Main.SwitchVaultCommand.Execute(path);
    }

    private void Scrim_Tapped(object sender, TappedRoutedEventArgs e) => Vm.CloseCommand.Execute(null);

    private void OpenNearbyPanel_Click(object sender, RoutedEventArgs e)
    {
        Vm.CloseCommand.Execute(null);
        Vm.Main.RequestOpenNetworkPanel();
    }

    private void Panel_Tapped(object sender, TappedRoutedEventArgs e) => e.Handled = true;

    /// <summary>Narrow windows use the whole window and swap the left menu for a drop-down.</summary>
    private void Scrim_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < NarrowBelow;
        NavPane.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        NavColumn.Width = narrow ? new GridLength(0) : new GridLength(268);
        NavCombo.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
        SectionTitle.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        Panel.Margin = narrow ? new Thickness(0) : new Thickness(24);
        Panel.CornerRadius = narrow ? new CornerRadius(0) : new CornerRadius(Skalda.Core.Theming.CoverGeometry.ShellCornerRadius);
        Panel.Width = narrow ? e.NewSize.Width : Math.Max(320, Math.Min(PanelWidth, e.NewSize.Width - 48));
        Panel.Height = narrow ? e.NewSize.Height : Math.Max(320, Math.Min(PanelHeight, e.NewSize.Height - 48));
        Panel.HorizontalAlignment = narrow ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
        Panel.VerticalAlignment = narrow ? VerticalAlignment.Stretch : VerticalAlignment.Center;
    }

    // ------------------------------------------------------------------ animation preview

    private int _previewStep;

    private void AnimationSetting_Changed(object sender, RoutedEventArgs e) => DispatcherQueue.TryEnqueue(PlayAnimationPreview);

    private void AnimationSpeed_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e) =>
        DispatcherQueue.TryEnqueue(PlayAnimationPreview);

    private void AnimationPreview_Click(object sender, RoutedEventArgs e) => PlayAnimationPreview();

    /// <summary>Moves the preview pill to the next label at the configured speed (it jumps when animations are off).</summary>
    private void PlayAnimationPreview()
    {
        if (AnimationPreview is null || AnimationPreviewPill is null) return;
        var labels = ((StackPanel)((Grid)AnimationPreview.Child).Children[0]).Children.OfType<FrameworkElement>().ToList();
        if (labels.Count == 0) return;
        var oldX = AnimationPreviewPill.Margin.Left;
        _previewStep = (_previewStep + 1) % labels.Count;
        var target = labels[_previewStep];
        var x = target.TransformToVisual((UIElement)AnimationPreview.Child).TransformPoint(new Windows.Foundation.Point(0, 0)).X + (target.ActualWidth - 18) / 2;
        AnimationPreviewPill.Margin = new Thickness(x, 0, 0, 4);
        Helpers.Motion.SlideFromX(AnimationPreviewPill, (float)(oldX - x));
    }
}
