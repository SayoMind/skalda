using Kerno.Core.Localization;
using Kerno.UI.WinUI.Helpers;
using Kerno.UI.WinUI.Views.Database;
using Kerno.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Kerno.UI.WinUI.Views;

/// <summary>
/// The cover picker (Notion style): tabs for gradients, solid colors, patterns and an uploaded image with its vertical
/// position. A click applies the cover at once; the slider previews while dragging and saves on release.
/// </summary>
internal static class CoverPicker
{
    public static Flyout Build(PageTabViewModel tab)
    {
        var flyout = new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        flyout.Opened += (_, _) => { if (flyout.Content is FrameworkElement fe) Helpers.Motion.Pop(fe); };
        var host = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, MinHeight = 200 };
        var bar = new SelectorBar();
        AutomationProperties.SetAutomationId(bar, "CoverPickerTabs");
        var pages = new (string Key, Func<UIElement> Build)[]
        {
            ("cover.gradients", () => Grid(Enumerable.Range(0, PageTabViewModel.GradientCount).Select(i =>
                Swatch(Bind.CoverBrush($"gradient:{i}"), $"{L.T("cover.gradients")} {i + 1}", "CoverGradient", () => Apply(tab, flyout, $"gradient:{i}"))))),
            ("cover.colors", () => Grid(PageTabViewModel.CoverColors.Select(hex =>
                Swatch(Bind.CoverBrush("color:" + hex), hex, "CoverColor", () => Apply(tab, flyout, "color:" + hex))))),
            ("cover.patterns", () => Grid(PageTabViewModel.CoverPatterns.Select(p =>
                Swatch(Bind.PatternBrush(p), L.T("cover.pattern." + p), "CoverPattern", () => Apply(tab, flyout, "pattern:" + p))))),
            ("cover.upload", () => UploadPage(tab, flyout)),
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
        bar.SelectedItem = bar.Items[tab.HasImageCover ? 3 : 0];

        var panel = new StackPanel { Spacing = 8, Width = 420, Children = { bar, host } };
        AutomationProperties.SetAutomationId(panel, "CoverPicker");
        flyout.Content = panel;
        return flyout;
    }

    private static void Apply(PageTabViewModel tab, Flyout flyout, string value)
    {
        tab.SetCoverCommand.Execute(value);
        flyout.Hide();
    }

    private static VariableSizedWrapGrid Grid(IEnumerable<UIElement> items)
    {
        var g = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, MaximumRowsOrColumns = 4, ItemWidth = 100, ItemHeight = 64 };
        foreach (var i in items) g.Children.Add(i);
        return g;
    }

    private static Button Swatch(Brush brush, string name, string id, Action click)
    {
        var b = new Button
        {
            Width = 92, Height = 56, Padding = new Thickness(0), CornerRadius = new CornerRadius(6),
            Content = new Border { Background = brush, CornerRadius = new CornerRadius(5), Width = 90, Height = 54 },
            BorderThickness = new Thickness(1), BorderBrush = DbUi.CardStroke,
        };
        AutomationProperties.SetName(b, name);
        AutomationProperties.SetAutomationId(b, id);
        ToolTipService.SetToolTip(b, name);
        b.Click += (_, _) => click();
        return b;
    }

    private static UIElement UploadPage(PageTabViewModel tab, Flyout flyout)
    {
        var upload = DbUi.Button(L.T("cover.uploadImage"), (_, _) => { flyout.Hide(); tab.UploadCoverCommand.Execute(null); }, id: "CoverUploadButton", subtle: false);
        upload.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        var panel = new StackPanel { Spacing = 10, Children = { upload, new TextBlock { Text = L.T("cover.uploadDesc"), TextWrapping = TextWrapping.Wrap, Foreground = DbUi.Secondary, FontSize = 12 } } };
        if (tab.HasImageCover)
        {
            var slider = new Slider
            {
                Header = L.T("cover.reposition"), Minimum = 0, Maximum = 100, StepFrequency = 1, Value = Math.Round(tab.CoverOffset * 100),
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            AutomationProperties.SetAutomationId(slider, "CoverPositionSlider");
            slider.ValueChanged += (_, e) => tab.SetCoverOffset(e.NewValue / 100, commit: false);
            slider.PointerCaptureLost += (_, _) => tab.SetCoverOffset(slider.Value / 100, commit: true);
            slider.KeyUp += (_, _) => tab.SetCoverOffset(slider.Value / 100, commit: true);
            panel.Children.Add(slider);
            panel.Children.Add(new TextBlock { Text = L.T("cover.repositionDesc"), TextWrapping = TextWrapping.Wrap, Foreground = DbUi.Secondary, FontSize = 12 });
        }
        if (tab.HasCover)
            panel.Children.Add(DbUi.Button(L.T("cover.remove"), (_, _) => { tab.RemoveCoverCommand.Execute(null); flyout.Hide(); }, id: "CoverRemoveButton", subtle: false));
        return panel;
    }
}
