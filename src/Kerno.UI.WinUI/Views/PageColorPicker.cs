using Kerno.Core.Localization;
using Kerno.Core.Theming;
using Kerno.UI.WinUI.Helpers;
using Kerno.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Kerno.UI.WinUI.Views;

/// <summary>
/// "Page background": the theme's own colour, eleven calm presets (warm paper, sand, peach, dusty rose, lavender, sky,
/// ocean, mint, sage, lemon, graphite) shown as they will look in the current theme, any colour (a compact colour
/// picker with HEX input), and "Reset to default". The choice is saved with the page and tints its tabs.
/// </summary>
internal static class PageColorPicker
{
    public static Flyout Create(Func<PageTabViewModel?> tab)
    {
        var flyout = new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        flyout.Opening += (_, _) => { if (tab() is { } t) flyout.Content = Build(t, flyout); };
        flyout.Opened += (_, _) => { if (flyout.Content is FrameworkElement fe) Motion.Pop(fe); };
        return flyout;
    }

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];
    private static Color ToColor(Rgb c) => Color.FromArgb(255, c.R, c.G, c.B);

    private static FrameworkElement Build(PageTabViewModel tab, Flyout flyout)
    {
        var dark = tab.Main.IsDarkTheme;
        var root = new StackPanel { Spacing = 10, Width = 300 };
        AutomationProperties.SetAutomationId(root, "PageColorPicker");
        root.Children.Add(new TextBlock { Text = L.T("pagecolor.title"), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });

        var grid = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 46, ItemHeight = 46, MaximumRowsOrColumns = 6 };
        grid.Children.Add(Swatch(tab, flyout, PageColors.Default, (Brush)Application.Current.Resources["KernoPageBackground"], tab.Background is null));
        foreach (var preset in PageColors.Presets)
        {
            var palette = PageColors.Adapt(preset.Key, dark)!;
            grid.Children.Add(Swatch(tab, flyout, preset.Key, new SolidColorBrush(ToColor(palette.Background)), tab.Background == preset.Key));
        }
        root.Children.Add(grid);

        // any colour: picked in a compact colour picker or typed as HEX, then adapted to the theme like the presets
        var custom = new Expander { Header = L.T("pagecolor.custom"), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetAutomationId(custom, "PageColorCustom");
        var start = PageColors.Seed(tab.Background) is { } seed ? ToColor(seed) : Color.FromArgb(255, 0x9C, 0xC8, 0xEE);
        var picker = new ColorPicker
        {
            Color = start, IsAlphaEnabled = false, IsMoreButtonVisible = false, IsColorSliderVisible = true, IsColorChannelTextInputVisible = false,
            IsHexInputVisible = true, ColorSpectrumShape = ColorSpectrumShape.Ring, Width = 260,
        };
        AutomationProperties.SetAutomationId(picker, "PageColorPickerControl");
        var apply = Toolbar.Accent(new Button { Content = L.T("pagecolor.apply") });
        AutomationProperties.SetAutomationId(apply, "PageColorApply");
        apply.Click += (_, _) =>
        {
            var c = picker.Color;
            tab.SetBackgroundCommand.Execute(new Rgb(c.R, c.G, c.B).Hex);
            flyout.Hide();
        };
        custom.Content = new StackPanel { Spacing = 8, Children = { picker, apply } };
        custom.IsExpanded = tab.Background is { } b && b.StartsWith('#');
        root.Children.Add(custom);

        var reset = Toolbar.Subtle(new Button { Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new FontIcon { Glyph = "", FontSize = 14 }, new TextBlock { Text = L.T("pagecolor.reset") } } } });
        AutomationProperties.SetAutomationId(reset, "PageColorReset");
        reset.IsEnabled = tab.Background is not null;
        reset.Click += (_, _) => { tab.SetBackgroundCommand.Execute(PageColors.Default); flyout.Hide(); };
        root.Children.Add(reset);
        root.Children.Add(new TextBlock { Text = L.T("pagecolor.hint"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Res("TextFillColorSecondaryBrush") });
        return root;
    }

    private static Button Swatch(PageTabViewModel tab, Flyout flyout, string key, Brush fill, bool selected)
    {
        var name = L.T("pagecolor." + key);
        var circle = new Grid { Width = 32, Height = 32 };
        circle.Children.Add(new Border { CornerRadius = new CornerRadius(16), Background = fill, BorderBrush = Res(selected ? "AccentFillColorDefaultBrush" : "CardStrokeColorDefaultBrush"), BorderThickness = new Thickness(selected ? 2 : 1) });
        if (selected) circle.Children.Add(new FontIcon { Glyph = "", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        var b = new Button
        {
            Content = circle, Width = 40, Height = 40, Padding = new Thickness(0), Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(20),
        };
        AutomationProperties.SetAutomationId(b, "PageColor_" + key);
        AutomationProperties.SetName(b, name);
        AutomationProperties.SetItemStatus(b, selected ? "selected" : "");
        ToolTipService.SetToolTip(b, name);
        b.Click += (_, _) => { tab.SetBackgroundCommand.Execute(key); flyout.Hide(); };
        return b;
    }
}
