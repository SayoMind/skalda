using Skalda.Core.Localization;
using Skalda.Core.Theming;
using Skalda.UI.WinUI.Helpers;
using Skalda.UI.WinUI.Views.Database;
using Skalda.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Skalda.UI.WinUI.Views;

/// <summary>
/// Concept A Cover Picker inside the unified Page Appearance menu:
/// 30 curated atmospheric covers grouped across 4 categories (Landscapes &amp; North, Warm Paper &amp; Linen,
/// Forest &amp; Berry Tones, Calm Geometry), plus Upload &amp; Custom solid color, contextual reposition slider, and remove.
/// </summary>
internal static class CoverPicker
{
    public static StackPanel BuildSection(PageTabViewModel tab, Action closeFlyout)
    {
        var dark = tab.Main.IsDarkTheme;
        var host = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, MinHeight = 152 };
        var bar = new WrapPanel { HorizontalSpacing = 6, VerticalSpacing = 6 };
        AutomationProperties.SetAutomationId(bar, "CoverPickerTabs");

        var pages = new List<(string TitleKey, string AutoSuffix, Func<UIElement> Build)>();
        foreach (var (category, titleKey, suffix) in ConceptACovers.Categories)
        {
            var cat = category;
            pages.Add((titleKey, suffix, () => Grid(ConceptACovers.ByCategory(cat).Select(def =>
            {
                var name = L.T(def.TitleKey);
                var selected = string.Equals(tab.Cover, def.Id, StringComparison.OrdinalIgnoreCase);
                return Swatch(Bind.ConceptACoverBrush(def.Id, thumbnail: true), name, "CoverPreset_" + def.Slug,
                    selected, dark, () => Apply(tab, closeFlyout, def.Id));
            }))));
        }
        pages.Add(("cover.upload", "upload", () => UploadAndCustomPage(tab, closeFlyout, dark)));

        var tabButtons = new List<Button>(pages.Count);
        void SelectTab(int index)
        {
            if (index < 0 || index >= pages.Count) return;
            for (var i = 0; i < tabButtons.Count; i++)
            {
                var isSelected = i == index;
                Toolbar.SetKind(tabButtons[i], isSelected ? "Accent" : "Subtle");
                Toolbar.RefreshTheme(tabButtons[i], dark);
                AutomationProperties.SetItemStatus(tabButtons[i], isSelected ? "selected" : "");
            }
            host.Content = pages[index].Build();
        }

        for (var idx = 0; idx < pages.Count; idx++)
        {
            var i = idx;
            var (titleKey, suffix, _) = pages[idx];
            var label = L.T(titleKey);
            var btn = Toolbar.Subtle(new Button
            {
                Content = new TextBlock { Text = label, FontSize = 12 },
                Height = 32,
                Padding = new Thickness(10, 0, 10, 0),
                CornerRadius = new CornerRadius(CoverGeometry.ShellInnerCornerRadius),
            });
            AutomationProperties.SetName(btn, label);
            AutomationProperties.SetAutomationId(btn, "CoverTab_" + suffix);
            btn.Click += (_, _) => SelectTab(i);
            tabButtons.Add(btn);
            bar.Children.Add(btn);
        }

        var initialTab = 0;
        if (tab.HasImageCover || (tab.Cover is { } cc && cc.StartsWith("color:", StringComparison.Ordinal)))
            initialTab = pages.Count - 1;
        else if (ConceptACovers.TryGet(tab.Cover) is { } currentDef)
        {
            var catIdx = ConceptACovers.Categories.ToList().FindIndex(c => c.Category == currentDef.Category);
            if (catIdx >= 0) initialTab = catIdx;
        }
        SelectTab(initialTab);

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
                        Children = { Icons.Create("arrows-vertical", 14), new TextBlock { Text = L.T("cover.repositionAction") } },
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
                    Children = { Icons.Create("trash", 14), new TextBlock { Text = L.T("cover.removeAction") } },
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

    private static void Apply(PageTabViewModel tab, Action closeFlyout, string value)
    {
        tab.SetCoverCommand.Execute(value);
        closeFlyout();
    }

    private static VariableSizedWrapGrid Grid(IEnumerable<UIElement> items)
    {
        var g = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, MaximumRowsOrColumns = 4, ItemWidth = 108, ItemHeight = 68 };
        foreach (var i in items) g.Children.Add(i);
        return g;
    }

    private static Button Swatch(Brush brush, string name, string id, bool selected, bool dark, Action click)
    {
        var inner = new Grid { Width = 100, Height = 58 };
        inner.Children.Add(new Border
        {
            Background = brush,
            CornerRadius = new CornerRadius(CoverGeometry.ConcentricInnerRadius(6, 1)),
            Width = 100,
            Height = 58,
        });
        if (dark) inner.Children.Add(new Border { Background = CoverPaint.Night("cover:" + id["CoverPreset_".Length..], true), CornerRadius = new CornerRadius(5) });
        if (selected)
        {
            var badgeBg = ThemeResolver.Brush("AccentFillColorDefaultBrush", dark);
            var badgeFg = ThemeResolver.Brush("TextOnAccentFillColorPrimaryBrush", dark);
            var check = Icons.Create("check", 10);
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
            Width = 102, Height = 62, Padding = new Thickness(0),
            CornerRadius = new CornerRadius(CoverGeometry.ShellInnerCornerRadius),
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

    private static UIElement UploadAndCustomPage(PageTabViewModel tab, Action closeFlyout, bool dark)
    {
        var upload = DbUi.Button(L.T("cover.uploadImage"), (_, _) => { closeFlyout(); tab.UploadCoverCommand.Execute(null); }, id: "CoverUploadButton", subtle: false);
        upload.Style = (Style)Application.Current.Resources["AccentButtonStyle"];

        var initial = tab.Cover is { } c && c.StartsWith("color:", StringComparison.Ordinal)
            && Rgb.TryParse(c[6..], out var parsed)
            ? parsed
            : ConceptATokens.Accents[0].LightFill;

        var customExpander = new Expander
        {
            Header = L.T("cover.custom"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(CoverGeometry.ShellCornerRadius),
            Content = CustomColorPicker.Create(
                initial,
                rgb => Apply(tab, closeFlyout, "color:" + rgb.Hex),
                hexAutomationId: "CoverHexInput",
                applyAutomationId: "CoverCustomApply"),
            IsExpanded = tab.Cover is { } cov && cov.StartsWith("color:", StringComparison.Ordinal),
        };
        AutomationProperties.SetAutomationId(customExpander, "CoverColorCustom");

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
                customExpander,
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
