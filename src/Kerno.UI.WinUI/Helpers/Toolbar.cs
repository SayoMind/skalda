using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Kerno.UI.WinUI.Helpers;

/// <summary>
/// One look for every toolbar control in the app: exactly 32 DIPs high, centred on one axis, a flat transparent
/// background at rest and a soft rounded (6 DIP) fill on hover. The primary action keeps the accent fill at the same
/// height and radius. Use <c>h:Toolbar.Kind="Subtle"</c> (or "Accent") in XAML, or <see cref="Subtle"/> from code.
/// </summary>
public static class Toolbar
{
    public const double Height = 32;
    public static readonly CornerRadius Radius = new(6);

    public static readonly DependencyProperty KindProperty = DependencyProperty.RegisterAttached(
        "Kind", typeof(string), typeof(Toolbar), new PropertyMetadata(null, (d, e) =>
        {
            if (d is not Control c) return;
            switch (e.NewValue as string)
            {
                case "Subtle": Subtle(c); break;
                case "Accent": Accent(c); break;
                case "Field": Field(c); break;
                case "Shell": Shell(c); break;
            }
        }));

    public static string? GetKind(DependencyObject d) => (string?)d.GetValue(KindProperty);
    public static void SetKind(DependencyObject d, string? value) => d.SetValue(KindProperty, value);

    private static void FixHeight(Control c)
    {
        c.Height = Height;
        c.MinHeight = Height;
        c.MaxHeight = Height;
        c.VerticalAlignment = VerticalAlignment.Center;
        c.VerticalContentAlignment = VerticalAlignment.Center;
        c.CornerRadius = Radius;
    }

    /// <summary>A flat toolbar button: transparent at rest, rounded subtle fill on hover and press.</summary>
    public static T Subtle<T>(T c) where T : Control
    {
        FixHeight(c);
        c.MinWidth = Height;
        c.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        c.BorderThickness = new Thickness(0);
        if (c.Padding == default || c.Padding == new Thickness(11, 5, 11, 6)) c.Padding = new Thickness(8, 0, 8, 0);
        foreach (var state in new[] { "", "PointerOver", "Pressed", "Disabled" })
            c.Resources["ButtonBorderBrush" + state] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        c.Resources["ButtonBackground"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        c.Resources["ButtonBackgroundDisabled"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        c.Resources["ButtonBackgroundPointerOver"] = Res("SubtleFillColorSecondaryBrush");
        c.Resources["ButtonBackgroundPressed"] = Res("SubtleFillColorTertiaryBrush");
        c.Resources["ButtonForegroundPointerOver"] = Res("TextFillColorPrimaryBrush");
        c.Resources["ButtonForegroundPressed"] = Res("TextFillColorSecondaryBrush");
        HoverTransition(c);
        return c;
    }

    /// <summary>The square icon buttons of the shell (sidebar button, Undo / Redo, the rail): subtle, 36×36 DIP.</summary>
    public const double ShellSize = 36;

    public static T Shell<T>(T c) where T : Control
    {
        Subtle(c);
        c.Height = c.MinHeight = c.MaxHeight = ShellSize;
        c.Width = c.MinWidth = ShellSize;
        c.Padding = new Thickness(0);
        return c;
    }

    /// <summary>The primary action: accent fill, same height and radius as everything around it.</summary>
    public static T Accent<T>(T c) where T : Control
    {
        if (c is Button b && Application.Current.Resources.TryGetValue("AccentButtonStyle", out var style)) b.Style = (Style)style;
        FixHeight(c);
        c.MinWidth = Height;
        c.Padding = new Thickness(12, 0, 12, 0);
        HoverTransition(c);
        return c;
    }

    /// <summary>A text field in a toolbar (search): the same 32 DIP box, text centred vertically.</summary>
    public static T Field<T>(T c) where T : Control
    {
        FixHeight(c);
        c.Padding = new Thickness(10, 5, 6, 5);
        return c;
    }

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    /// <summary>The hover/press fill fades in (120 ms × the animation speed) instead of switching.</summary>
    private static void HoverTransition(Control c)
    {
        c.Loaded += (_, _) =>
        {
            if (Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(c) == 0) return;
            if (FindPresenter(c) is { } presenter)
                presenter.BackgroundTransition = Services.AnimationConfigService.IsEnabled
                    ? new BrushTransition { Duration = Services.AnimationConfigService.Duration(120) } : null;
        };
    }

    private static ContentPresenter? FindPresenter(DependencyObject root)
    {
        for (var i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            if (child is ContentPresenter { Name: "ContentPresenter" } p) return p;
            if (FindPresenter(child) is { } found) return found;
        }
        return null;
    }
}
