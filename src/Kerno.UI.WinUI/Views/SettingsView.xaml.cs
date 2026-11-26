using Kerno.ViewModels.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Kerno.UI.WinUI.Views;

/// <summary>The settings hub overlay. Logic lives in <see cref="SettingsViewModel"/>; this class keeps the menu and the drop-down in sync.</summary>
public sealed partial class SettingsView : UserControl
{
    private const double NarrowBelow = 760;
    public const double PanelWidth = 1000, PanelHeight = 720;
    private bool _syncing;
    private Kerno.Core.Theming.AdaptiveControlPalette? _navPalette;

    public SettingsView()
    {
        InitializeComponent();
        Loaded += (_, _) => RefreshTheme();
        ActualThemeChanged += (_, _) => RefreshTheme();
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
    /// The left menu is chrome: it gets the window material or the gradient chosen in Appearance &amp; Themes. The content on the
    /// right stays opaque (<c>KernoSettingsContentBackground</c>), so text is never read over a see-through surface.
    /// </summary>
    public void SetNavBackground(Microsoft.UI.Xaml.Media.Brush brush, Kerno.Core.Theming.AdaptiveControlPalette? navPalette = null)
    {
        NavPane.Background = brush;
        _navPalette = navPalette;
        ApplyNavPalette();
    }

    /// <summary>Synchronizes the entire settings overlay tree with the live Light or Dark theme.</summary>
    public void RefreshTheme(bool? isDarkOverride = null)
    {
        var dark = isDarkOverride ?? (ActualTheme != ElementTheme.Default
            ? ActualTheme == ElementTheme.Dark
            : Helpers.ThemeResolver.IsDark);
        var target = dark ? ElementTheme.Dark : ElementTheme.Light;
        if (isDarkOverride.HasValue && RequestedTheme != target) RequestedTheme = target;
        var primary = Helpers.ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
        Foreground = primary;
        SectionTitle.Foreground = primary;
        NavCombo.Foreground = primary;
        Scrim.Background = Helpers.ThemeResolver.Brush("SmokeFillColorDefaultBrush", dark);
        Panel.Background = Helpers.ThemeResolver.Brush("KernoSettingsContentBackground", dark);
        Panel.BorderBrush = Helpers.ThemeResolver.Brush("SurfaceStrokeColorDefaultBrush", dark);
        StorageStatusCard.Background = Helpers.ThemeResolver.Brush("CardBackgroundFillColorDefaultBrush", dark);
        StorageStatusCard.BorderBrush = Helpers.ThemeResolver.Brush("CardStrokeColorDefaultBrush", dark);
        AnimationPreview.Background = Helpers.ThemeResolver.Brush("CardBackgroundFillColorDefaultBrush", dark);
        AnimationPreview.BorderBrush = Helpers.ThemeResolver.Brush("CardStrokeColorDefaultBrush", dark);
        SectionTitle.Foreground = primary;
        Helpers.Toolbar.RefreshTheme(SettingsCloseButton, dark);
        RefreshControlsInSubtree(CategoryContent, dark, primary);
        ApplyNavPalette();
        AccountsHost.RefreshTheme();
    }

    private void ApplyNavPalette()
    {
        var dark = Helpers.ThemeResolver.IsDark;
        var fg = _navPalette is { } p ? Helpers.ThemeResolver.ToBrush(p.PrimaryText) : Helpers.ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
        NavPane.RequestedTheme = _navPalette is { } np ? (np.IsDarkSurface ? ElementTheme.Dark : ElementTheme.Light) : (dark ? ElementTheme.Dark : ElementTheme.Light);
        NavList.Foreground = fg;
        foreach (var item in NavList.Items)
            if (NavList.ContainerFromItem(item) is ListViewItem lvi) ApplyNavContainerPalette(lvi);
    }

    private void ApplyNavContainerPalette(Microsoft.UI.Xaml.Controls.Primitives.SelectorItem? container)
    {
        if (container is null) return;
        var dark = Helpers.ThemeResolver.IsDark;
        var fg = _navPalette is { } p ? Helpers.ThemeResolver.ToBrush(p.PrimaryText) : Helpers.ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
        container.Foreground = fg;
        foreach (var d in Descendants(container))
        {
            if (d is TextBlock tb) tb.Foreground = fg;
            else if (d is PathIcon pi) pi.Foreground = fg;
        }
    }

    private static void RefreshControlsInSubtree(DependencyObject root, bool dark, Microsoft.UI.Xaml.Media.Brush primary)
    {
        var secondary = Helpers.ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);
        foreach (var d in Descendants(root))
        {
            switch (d)
            {
                case Button b when Helpers.Toolbar.GetKind(b) is not null:
                    Helpers.Toolbar.RefreshTheme(b, dark);
                    break;
                case ToggleSwitch ts:
                    ts.Foreground = primary;
                    break;
                case ComboBox cb:
                    cb.Foreground = primary;
                    break;
                case TextBox tb:
                    tb.Foreground = primary;
                    tb.Resources["TextControlForeground"] = Helpers.ThemeResolver.CloneBrush(primary);
                    tb.Resources["TextControlPlaceholderForeground"] = Helpers.ThemeResolver.CloneBrush(secondary);
                    break;
                case NumberBox nb:
                    nb.Foreground = primary;
                    break;
                case Expander exp:
                    exp.Foreground = primary;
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

    /// <summary>
    /// The dialog panel inside the scrim: <see cref="Helpers.Motion.Overlay"/> plays the overlay preset on it (the same 160 ms GPU
    /// entrance as every other overlay). It used to get its own spring pop from a Visibility callback, started before the first layout
    /// of the cold tree — the scale centre was 0,0 and the frame stalled — which is what made Settings feel slow.
    /// </summary>
    public FrameworkElement PanelElement => Panel;

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: Kerno.Core.Theming.ThemeSpec spec }) Vm.ApplyPresetCommand.Execute(spec);
    }

    private void DeleteTheme_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: Kerno.Core.Theming.ThemeSpec spec }) Vm.DeleteMyThemeCommand.Execute(spec);
    }

    private void OnVmChanged()
    {
        if (Vm is null) return;
        Bindings.Update();
        AccountsHost.Attach(Vm.Main.Identity);
        Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SettingsViewModel.SelectedTitle) or nameof(SettingsViewModel.SelectedCategory) or "") SyncSelection();
            if (e.PropertyName == nameof(SettingsViewModel.SelectedCategory)) Helpers.Motion.Enter(CategoryContent, 6);
        };

        SyncSelection();
    }

    private void SyncSelection()
    {
        if (Vm is null) return;
        _syncing = true;
        try
        {
            NavList.SelectedItem = Vm.SelectedCategory;
            NavCombo.SelectedItem = Vm.SelectedCategory;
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

    private void LanguageList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is LanguageOption o) Vm.SelectLanguageCommand.Execute(o.Tag);
    }

    private void RecentVault_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string path }) Vm.Main.SwitchVaultCommand.Execute(path);
    }

    private void Scrim_Tapped(object sender, TappedRoutedEventArgs e) => Vm.CloseCommand.Execute(null);

    private void Panel_Tapped(object sender, TappedRoutedEventArgs e) => e.Handled = true;

    /// <summary>Narrow windows use the whole window and swap the left menu for a drop-down.</summary>
    private void Scrim_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < NarrowBelow;
        NavPane.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        NavColumn.Width = narrow ? new GridLength(0) : new GridLength(260);
        NavCombo.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
        SectionTitle.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        Panel.Margin = narrow ? new Thickness(0) : new Thickness(24);
        Panel.CornerRadius = narrow ? new CornerRadius(0) : new CornerRadius(8);
        // A fixed size: switching categories or languages never resizes the dialog; only the right-hand page scrolls.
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
