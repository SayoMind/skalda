using Kerno.ViewModels.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Kerno.UI.WinUI.Views;

/// <summary>The settings hub overlay. Logic lives in <see cref="SettingsViewModel"/>; this class keeps the menu and the drop-down in sync.</summary>
public sealed partial class SettingsView : UserControl
{
    private const double NarrowBelow = 760;
    private bool _syncing;

    public SettingsView()
    {
        InitializeComponent();
    }

    public static readonly DependencyProperty VmProperty = DependencyProperty.Register(
        nameof(Vm), typeof(SettingsViewModel), typeof(SettingsView), new PropertyMetadata(null, (d, _) => ((SettingsView)d).OnVmChanged()));

    public SettingsViewModel Vm
    {
        get => (SettingsViewModel)GetValue(VmProperty);
        set => SetValue(VmProperty, value);
    }

    /// <summary>Sets the panel material (acrylic or solid) chosen in Appearance &amp; Themes.</summary>
    public void SetPanelBackground(Microsoft.UI.Xaml.Media.Brush brush) => Panel.Background = brush;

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
        Panel.Width = narrow ? e.NewSize.Width : double.NaN;
        Panel.Height = narrow ? e.NewSize.Height : double.NaN;
        Panel.HorizontalAlignment = narrow ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
        Panel.VerticalAlignment = narrow ? VerticalAlignment.Stretch : VerticalAlignment.Center;
    }
}
