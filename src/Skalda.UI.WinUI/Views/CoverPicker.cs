using Skalda.Core.Localization;
using Skalda.UI.WinUI.Helpers;
using Skalda.UI.WinUI.Views.Database;
using Skalda.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Skalda.UI.WinUI.Views;

/// <summary>
/// Cover section inside the unified Page Appearance menu: tabs for gradients, solid colors, patterns and uploaded images, plus
/// contextual reposition slider and remove button when a cover is active.
/// </summary>
internal static class CoverPicker
{
    public static StackPanel BuildSection(PageTabViewModel tab, Action closeFlyout)
    {
        var dark = tab.Main.IsDarkTheme;
        var host = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, MinHeight = 136 };
        var bar = new SelectorBar();
        AutomationProperties.SetAutomationId(bar, "CoverPickerTabs");
        var pages = new (string Key, Func<UIElement> Build)[]
        {
            ("cover.colors", () => BuildColorsPage(tab, closeFlyout, dark)),
            ("cover.gradients", () => Grid(Enumerable.Range(0, PageTabViewModel.GradientCount).Select(i =>
            {
                var key = $"gradient:{i}";
                return Swatch(Bind.CoverBrush(key), $"{L.T("cover.gradients")} {i + 1}", "CoverGradient",
                    string.Equals(tab.Cover, key, StringComparison.OrdinalIgnoreCase), dark, () => Apply(tab, closeFlyout, key));
            }))),
            ("cover.patterns", () => Grid(PageTabViewModel.CoverPatterns.Select(p =>
            {
                var key = "pattern:" + p;
                return Swatch(Bind.PatternBrush(p), L.T("cover.pattern." + p), "CoverPattern",
                    string.Equals(tab.Cover, key, StringComparison.OrdinalIgnoreCase), dark, () => Apply(tab, closeFlyout, key));
            }))),
            ("cover.upload", () => UploadPage(tab, closeFlyout, dark)),
        };
        foreach (var (key, _) in pages)
        {
            var item = new SelectorBarItem { Text = L.T(key) };
            AutomationProperties.SetName(item, L.T(key));
            AutomationProperties.SetAutomationId(item, "CoverTab_" + key[6..]);
            bar.Items.Add(item);
        }
        bar.SelectionChanged += (_, _) =>
        {
            var i = bar.Items.IndexOf(bar.SelectedItem);
            host.Content = i >= 0 ? pages[i].Build() : null;
        };
        var initialTab = tab.HasImageCover ? 3
            : tab.Cover is { } c && c.StartsWith("gradient:", StringComparison.Ordinal) ? 1
            : tab.Cover is { } cp && cp.StartsWith("pattern:", StringComparison.Ordinal) ? 2
            : 0;
        bar.SelectedItem = bar.Items[initialTab];

        var section = new StackPanel { Spacing = 8 };
        AutomationProperties.SetAutomationId(section, "CoverPicker");
        section.Children.Add(new TextBlock
        {
            Text = L.T("cover.sectionTitle"),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = PageSurface.ThemeBrush("TextFillColorPrimaryBrush", dark),
        });
        section.Children.Add(bar);
        section.Children.Add(host);

        if (tab.HasCover)
        {
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            StackPanel? repositionHost = null;

            if (tab.HasImageCover)
            {
                repositionHost = BuildRepositionSlider(tab, dark);
                repositionHost.Visibility = Visibility.Collapsed;
                var repoBtn = Toolbar.Subtle(new Button
                {
                    Content = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 6,
                        Children = { Skalda.UI.WinUI.Helpers.Icons.FromGlyph("", 14), new TextBlock { Text = L.T("cover.repositionAction") } },
                    },
                });
                AutomationProperties.SetAutomationId(repoBtn, "RepositionCoverButton");
                repoBtn.Click += (_, _) => repositionHost.Visibility = repositionHost.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
                actions.Children.Add(repoBtn);
            }

            var removeBtn = Toolbar.Subtle(new Button
            {
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    Children = { Skalda.UI.WinUI.Helpers.Icons.FromGlyph("", 14), new TextBlock { Text = L.T("cover.removeAction") } },
                },
            });
            AutomationProperties.SetAutomationId(removeBtn, "RemoveCoverButton");
            removeBtn.Click += (_, _) => { tab.RemoveCoverCommand.Execute(null); closeFlyout(); };
            actions.Children.Add(removeBtn);

            section.Children.Add(actions);
            if (repositionHost is not null) section.Children.Add(repositionHost);
        }

        return section;
    }

    private static StackPanel BuildColorsPage(PageTabViewModel tab, Action closeFlyout, bool dark)
    {
        var swatches = Grid(PageTabViewModel.CoverColors.Select(hex =>
        {
            var key = "color:" + hex;
            return Swatch(Bind.CoverBrush(key), hex, "CoverColor",
                string.Equals(tab.Cover, key, StringComparison.OrdinalIgnoreCase), dark, () => Apply(tab, closeFlyout, key));
        }));
        var initial = tab.Cover is { } c && c.StartsWith("color:", StringComparison.Ordinal)
            && Skalda.Core.Theming.Rgb.TryParse(c[6..], out var parsed)
            ? parsed
            : Skalda.Core.Theming.Rgb.Parse(PageTabViewModel.CoverColors[0]);
        var customExpander = new Expander
        {
            Header = L.T("cover.custom"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = CustomColorPicker.Create(
                initial,
                rgb => Apply(tab, closeFlyout, "color:" + rgb.Hex),
                hexAutomationId: "CoverHexInput",
                applyAutomationId: "CoverCustomApply"),
            IsExpanded = tab.Cover is { } cov && cov.StartsWith("color:", StringComparison.Ordinal)
                && !PageTabViewModel.CoverColors.Any(p => string.Equals("color:" + p, cov, StringComparison.OrdinalIgnoreCase)),
        };
        AutomationProperties.SetAutomationId(customExpander, "CoverColorCustom");
        return new StackPanel { Spacing = 8, Children = { swatches, customExpander } };
    }

    private static void Apply(PageTabViewModel tab, Action closeFlyout, string value)
    {
        tab.SetCoverCommand.Execute(value);
        closeFlyout();
    }

    private static VariableSizedWrapGrid Grid(IEnumerable<UIElement> items)
    {
        var g = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, MaximumRowsOrColumns = 4, ItemWidth = 88, ItemHeight = 60 };
        foreach (var i in items) g.Children.Add(i);
        return g;
    }

    private static Button Swatch(Brush brush, string name, string id, bool selected, bool dark, Action click)
    {
        var inner = new Grid { Width = 80, Height = 50 };
        inner.Children.Add(new Border { Background = brush, CornerRadius = new CornerRadius(5), Width = 80, Height = 50 });
        if (selected)
        {
            var badgeBg = ThemeResolver.Brush("AccentFillColorDefaultBrush", dark);
            var badgeFg = ThemeResolver.Brush("TextOnAccentFillColorPrimaryBrush", dark);
            var check = Skalda.UI.WinUI.Helpers.Icons.FromGlyph("", 10);
            check.Foreground = badgeFg;
            inner.Children.Add(new Border
            {
                Width = 18,
                Height = 18,
                CornerRadius = new CornerRadius(9),
                Background = badgeBg,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 4, 4, 0),
                Child = check,
            });
        }
        var b = new Button
        {
            Width = 82, Height = 52, Padding = new Thickness(0), CornerRadius = new CornerRadius(6),
            Content = inner,
            BorderThickness = new Thickness(selected ? 2 : 1),
            BorderBrush = PageSurface.ThemeBrush(selected ? "AccentFillColorDefaultBrush" : "CardStrokeColorDefaultBrush", dark),
        };
        AutomationProperties.SetName(b, name);
        AutomationProperties.SetAutomationId(b, id);
        AutomationProperties.SetItemStatus(b, selected ? "selected" : "");
        ToolTipService.SetToolTip(b, name);
        b.Click += (_, _) => click();
        return b;
    }

    private static UIElement UploadPage(PageTabViewModel tab, Action closeFlyout, bool dark)
    {
        var upload = DbUi.Button(L.T("cover.uploadImage"), (_, _) => { closeFlyout(); tab.UploadCoverCommand.Execute(null); }, id: "CoverUploadButton", subtle: false);
        upload.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        return new StackPanel
        {
            Spacing = 8,
            Children =
            {
                upload,
                new TextBlock
                {
                    Text = L.T("cover.uploadDesc"),
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = PageSurface.ThemeBrush("TextFillColorSecondaryBrush", dark),
                    FontSize = 12,
                },
            },
        };
    }

    private static StackPanel BuildRepositionSlider(PageTabViewModel tab, bool dark)
    {
        var slider = new Slider
        {
            Header = L.T("cover.reposition"),
            Minimum = 0,
            Maximum = 100,
            StepFrequency = 1,
            Value = Math.Round(tab.CoverOffset * 100),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetAutomationId(slider, "CoverOffsetSlider");
        slider.ValueChanged += (_, e) => tab.SetCoverOffset(e.NewValue / 100, commit: false);
        slider.PointerCaptureLost += (_, _) => tab.SetCoverOffset(slider.Value / 100, commit: true);
        slider.KeyUp += (_, _) => tab.SetCoverOffset(slider.Value / 100, commit: true);
        return new StackPanel
        {
            Spacing = 6,
            Children =
            {
                slider,
                new TextBlock
                {
                    Text = L.T("cover.repositionDesc"),
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = PageSurface.ThemeBrush("TextFillColorSecondaryBrush", dark),
                    FontSize = 12,
                },
            },
        };
    }
}
