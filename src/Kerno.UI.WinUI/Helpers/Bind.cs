using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Kerno.ViewModels;

namespace Kerno.UI.WinUI.Helpers;

/// <summary>Pure functions used from x:Bind (instead of value converters).</summary>
public static class Bind
{
    public static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility Collapsed(bool value) => value ? Visibility.Collapsed : Visibility.Visible;
    public static Visibility VisibleIfText(string? value) => string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
    public static bool Not(bool value) => !value;

    public static GridLength SidebarColumn(double width, bool open) => new(open ? width : 0);

    public static FontFamily Font(string font) => (FontFamily)Application.Current.Resources[font switch
    {
        "serif" => "KernoSerifFont",
        "mono" => "KernoMonoFont",
        _ => "KernoSansFont",
    }];

    public static double TitleSize(bool small) => small ? 32 : 40;
    public static double BodySize(double size, bool small) => small ? size * 0.875 : size;
    public static double ContentMaxWidth(bool fullWidth) => fullWidth ? double.PositiveInfinity : 900;
    public static Thickness Indent(double left) => new(left, 2, 0, 2);
    public static string FavoriteText(bool isFavorite) => isFavorite ? "Remove from favorites" : "Add to favorites";
    public static Windows.UI.Text.FontWeight HeadingWeight(bool heading) => heading ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
    public static bool IsTheme(string current, string theme) => current == theme;
    public static bool IsFont(string current, string font) => current == font;

    private static readonly (Color A, Color B)[] Gradients =
    [
        (Color.FromArgb(255, 255, 154, 139), Color.FromArgb(255, 255, 106, 136)),
        (Color.FromArgb(255, 132, 250, 176), Color.FromArgb(255, 143, 211, 244)),
        (Color.FromArgb(255, 161, 140, 209), Color.FromArgb(255, 251, 194, 235)),
        (Color.FromArgb(255, 246, 211, 101), Color.FromArgb(255, 253, 160, 133)),
        (Color.FromArgb(255, 102, 126, 234), Color.FromArgb(255, 118, 75, 162)),
        (Color.FromArgb(255, 67, 233, 123), Color.FromArgb(255, 56, 249, 215)),
        (Color.FromArgb(255, 48, 207, 208), Color.FromArgb(255, 51, 8, 103)),
        (Color.FromArgb(255, 224, 195, 252), Color.FromArgb(255, 142, 197, 252)),
    ];

    /// <summary>Brush for a page cover value: "gradient:&lt;n&gt;", "color:#RRGGBB"; anything else is neutral.</summary>
    public static Brush CoverBrush(string? cover)
    {
        if (cover is not null && cover.StartsWith("gradient:", StringComparison.Ordinal) && int.TryParse(cover[9..], out var n))
        {
            var (a, b) = Gradients[((n % Gradients.Length) + Gradients.Length) % Gradients.Length];
            var brush = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 1) };
            brush.GradientStops.Add(new GradientStop { Color = a, Offset = 0 });
            brush.GradientStops.Add(new GradientStop { Color = b, Offset = 1 });
            return brush;
        }
        if (cover is not null && cover.StartsWith("color:#", StringComparison.Ordinal) && cover.Length == 13
            && uint.TryParse(cover[7..], System.Globalization.NumberStyles.HexNumber, null, out var rgb))
            return new SolidColorBrush(Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        return new SolidColorBrush(Colors.Gray);
    }
}

/// <summary>Attached property that renders search snippet runs with highlighted matches.</summary>
public static class Snippet
{
    public static readonly DependencyProperty RunsProperty = DependencyProperty.RegisterAttached(
        "Runs", typeof(object), typeof(Snippet), new PropertyMetadata(null, OnRunsChanged));

    public static object? GetRuns(DependencyObject o) => o.GetValue(RunsProperty);
    public static void SetRuns(DependencyObject o, object? value) => o.SetValue(RunsProperty, value);

    private static void OnRunsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb) return;
        tb.Inlines.Clear();
        if (e.NewValue is not IEnumerable<SnippetRun> runs) return;
        foreach (var r in runs)
        {
            var run = new Run { Text = r.Text };
            if (r.IsMatch)
            {
                var bold = new Bold();
                bold.Inlines.Add(run);
                tb.Inlines.Add(bold);
            }
            else
            {
                tb.Inlines.Add(run);
            }
        }
    }
}
