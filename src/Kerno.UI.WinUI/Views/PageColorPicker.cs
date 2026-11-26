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
/// Unified page appearance menu (background swatches, custom OKLCH hex color, reset, and full cover picker/controls).
/// Opens from the top-bar palette button, the page options menu, or "Add cover" in the header.
/// </summary>
internal static class PageColorPicker
{
    public static Flyout Create(Func<PageTabViewModel?> tab, Func<bool>? focusCover = null)
    {
        var flyout = new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        ScrollViewer? scroller = null;
        FrameworkElement? coverSection = null;
        flyout.Opening += (_, _) =>
        {
            if (tab() is { } t)
            {
                flyout.Content = Build(t, flyout, out scroller, out coverSection);
                ThemeResolver.SyncFlyoutTheme(flyout);
            }
        };
        flyout.Opened += (_, _) =>
        {
            if (flyout.Content is FrameworkElement fe) Motion.Pop(fe);
            if (focusCover?.Invoke() == true && scroller is not null && coverSection is not null)
                coverSection.StartBringIntoView();
        };
        return flyout;
    }

    private static Brush Res(string key, bool dark) => PageSurface.ThemeBrush(key, dark);
    private static Color ToColor(Rgb c) => Color.FromArgb(255, c.R, c.G, c.B);

    private static FrameworkElement Build(PageTabViewModel tab, Flyout flyout, out ScrollViewer scroller, out FrameworkElement coverSection)
    {
        var dark = tab.Main.IsDarkTheme;
        var root = new StackPanel { Spacing = 10, Width = 368, RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light };
        AutomationProperties.SetAutomationId(root, "PageColorPicker");
        root.Children.Add(new TextBlock
        {
            Text = L.T("pagecolor.title"),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = Res("TextFillColorPrimaryBrush", dark),
        });

        var grid = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 46, ItemHeight = 46, MaximumRowsOrColumns = 6 };
        grid.Children.Add(Swatch(tab, flyout, PageColors.Default, Res("KernoPageBackground", dark), tab.Background is null, dark));
        foreach (var preset in PageColors.Presets)
        {
            var palette = PageColors.Adapt(preset.Key, dark)!;
            grid.Children.Add(Swatch(tab, flyout, preset.Key, new SolidColorBrush(ToColor(palette.Background)), tab.Background == preset.Key, dark));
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

        var reset = Toolbar.Subtle(new Button { Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Kerno.UI.WinUI.Helpers.Icons.FromGlyph("", 14), new TextBlock { Text = L.T("pagecolor.reset") } } } });
        AutomationProperties.SetAutomationId(reset, "PageColorReset");
        reset.IsEnabled = tab.Background is not null;
        reset.Click += (_, _) => { tab.SetBackgroundCommand.Execute(PageColors.Default); flyout.Hide(); };
        root.Children.Add(reset);
        root.Children.Add(new TextBlock { Text = L.T("pagecolor.hint"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Res("TextFillColorSecondaryBrush", dark) });

        root.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(0, 4, 0, 4),
            Background = Res("DividerStrokeColorDefaultBrush", dark),
        });

        var cover = CoverPicker.BuildSection(tab, flyout.Hide);
        coverSection = cover;
        root.Children.Add(cover);

        scroller = new ScrollViewer
        {
            MaxHeight = 520,
            HorizontalScrollMode = ScrollMode.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(0, 0, 4, 0),
            Content = root,
        };
        return scroller;
    }

    private static Button Swatch(PageTabViewModel tab, Flyout flyout, string key, Brush fill, bool selected, bool dark)
    {
        var name = L.T("pagecolor." + key);
        var circle = new Grid { Width = 32, Height = 32 };
        circle.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(16),
            Background = fill,
            BorderBrush = Res(selected ? "AccentFillColorDefaultBrush" : "CardStrokeColorDefaultBrush", dark),
            BorderThickness = new Thickness(selected ? 2 : 1),
        });
        if (selected)
        {
            var bgColor = fill is SolidColorBrush scb ? ThemeResolver.ToRgb(scb.Color) : (dark ? new Rgb(0x1E, 0x1E, 0x1E) : new Rgb(0xFF, 0xFF, 0xFF));
            var check = Kerno.UI.WinUI.Helpers.Icons.FromGlyph("", 12);
            check.Foreground = ThemeResolver.ToBrush(Wcag.BestTextColor(bgColor));
            circle.Children.Add(check);
        }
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
