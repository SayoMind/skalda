using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Skalda.UI.WinUI.Views.Database;

/// <summary>Small factory helpers so the code-built database views stay readable.</summary>
internal static class DbUi
{
    private static readonly Dictionary<string, Color> Colors = new()
    {
        ["gray"] = Color.FromArgb(255, 120, 119, 116), ["brown"] = Color.FromArgb(255, 159, 107, 83), ["orange"] = Color.FromArgb(255, 217, 115, 13),
        ["yellow"] = Color.FromArgb(255, 203, 145, 47), ["green"] = Color.FromArgb(255, 68, 131, 97), ["blue"] = Color.FromArgb(255, 51, 126, 169),
        ["purple"] = Color.FromArgb(255, 144, 101, 176), ["pink"] = Color.FromArgb(255, 193, 76, 138), ["red"] = Color.FromArgb(255, 212, 76, 71),
    };

    public static readonly string[] OptionColors = ["default", "gray", "brown", "orange", "yellow", "green", "blue", "purple", "pink", "red"];

    public static Brush Res(string key) => Helpers.ThemeResolver.Brush(key, Helpers.ThemeResolver.IsDark);
    public static Brush Primary => Res("TextFillColorPrimaryBrush");
    public static Brush Divider => Res("DividerStrokeColorDefaultBrush");
    public static Brush Secondary => Res("TextFillColorSecondaryBrush");
    public static Brush Tertiary => Res("TextFillColorTertiaryBrush");
    public static Brush Card => Res("CardBackgroundFillColorDefaultBrush");
    public static Brush CardStroke => Res("CardStrokeColorDefaultBrush");
    public static Brush Transparent => new SolidColorBrush(Microsoft.UI.Colors.Transparent);

    /// <summary>Translucent chip background (works in light and dark themes).</summary>
    public static Brush ChipBrush(string color) =>
        new SolidColorBrush(Colors.TryGetValue(color, out var c) ? Color.FromArgb(70, c.R, c.G, c.B) : Color.FromArgb(40, 128, 128, 128));

    public static Brush ColorBrush(string color) =>
        new SolidColorBrush(Colors.TryGetValue(color, out var c) ? c : Color.FromArgb(255, 128, 128, 128));

    public static TextBlock Text(string text, double size = 14, Brush? fg = null, bool bold = false, bool trim = true)
    {
        var t = new TextBlock { Text = text, FontSize = size, VerticalAlignment = VerticalAlignment.Center };
        if (fg is not null) t.Foreground = fg;
        if (bold) t.FontWeight = FontWeights.SemiBold;
        if (trim) { t.TextTrimming = TextTrimming.CharacterEllipsis; t.TextWrapping = TextWrapping.NoWrap; Helpers.TextTrimmingToolTip.Enable(t); }
        return t;
    }

    public static PathIcon Glyph(string glyph, double size = 12) => Helpers.Icons.FromGlyph(glyph, size);

    public static Button Button(object content, RoutedEventHandler click, string? name = null, string? id = null, bool subtle = true)
    {
        var b = new Button { Content = content, Padding = new Thickness(8, 3, 8, 3), MinWidth = 32, MinHeight = 32 };
        if (subtle) Helpers.Toolbar.Subtle(b);
        b.Click += click;
        if (name is not null) { AutomationProperties.SetName(b, name); ToolTipService.SetToolTip(b, name); }
        if (id is not null) AutomationProperties.SetAutomationId(b, id);
        return b;
    }

    public static StackPanel Row(double spacing, params UIElement[] children)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
        foreach (var c in children) p.Children.Add(c);
        return p;
    }

    public static Border Chip(string name, string color, double size = 12)
    {
        var page = Helpers.PageSurface.Active.Color;
        var pageRgb = new Skalda.Core.Theming.Rgb(page.R, page.G, page.B);
        var (tint, alpha) = Colors.TryGetValue(color, out var c)
            ? (new Skalda.Core.Theming.Rgb(c.R, c.G, c.B), 70.0 / 255.0)
            : (new Skalda.Core.Theming.Rgb(128, 128, 128), 40.0 / 255.0);
        var eff = Skalda.Core.Theming.AdaptiveContrastEngine.ComputeEffectiveBackground(pageRgb, (tint, alpha));
        var ink = Skalda.Core.Theming.AdaptiveContrastEngine.SelectBestInk([eff], Skalda.Core.Theming.Wcag.AaNormalText);
        var fg = new SolidColorBrush(Color.FromArgb(255, ink.R, ink.G, ink.B));
        return new Border
        {
            Background = ChipBrush(color),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(6, 1, 6, 1),
            Child = Text(name, size, fg),
        };
    }

    public static MenuFlyoutItem Item(string text, Action click, string? glyph = null)
    {
        var i = new MenuFlyoutItem { Text = text };
        if (glyph is not null) i.Icon = Helpers.Icons.FromGlyph(glyph);
        i.Click += (_, _) => click();
        return i;
    }

    public static ToggleMenuFlyoutItem Toggle(string text, bool on, Action<bool> changed)
    {
        var i = new ToggleMenuFlyoutItem { Text = text, IsChecked = on };
        i.Click += (s, _) => changed(((ToggleMenuFlyoutItem)s).IsChecked);
        return i;
    }

    public static MenuFlyoutSubItem Sub(string text, string? glyph = null)
    {
        var s = new MenuFlyoutSubItem { Text = text };
        if (glyph is not null) s.Icon = Helpers.Icons.FromGlyph(glyph);
        return s;
    }
}
