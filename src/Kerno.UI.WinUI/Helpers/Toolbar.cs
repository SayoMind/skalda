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
                case "ShellPill": ShellPill(c); break;
                case "Plate": Plate(c); break;
                case "Breadcrumb": BreadcrumbLink(c); break;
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
        foreach (var (theme, dark) in new[] { ("Light", false), ("Dark", true) })
        {
            var d = c.Resources.ThemeDictionaries.TryGetValue(theme, out var existing) && existing is ResourceDictionary rd
                ? rd : (ResourceDictionary)(c.Resources.ThemeDictionaries[theme] = new ResourceDictionary());
            d["ButtonBackgroundPointerOver"] = PageSurface.ThemeBrush("SubtleFillColorSecondaryBrush", dark);
            d["ButtonBackgroundPressed"] = PageSurface.ThemeBrush("SubtleFillColorTertiaryBrush", dark);
            d["ButtonForegroundPointerOver"] = PageSurface.ThemeBrush("TextFillColorPrimaryBrush", dark);
            d["ButtonForegroundPressed"] = PageSurface.ThemeBrush("TextFillColorSecondaryBrush", dark);
        }
        CalmFocus(c);
        HoverTransition(c);
        return c;
    }

    /// <summary>
    /// The keyboard focus ring of toolbar and shell buttons: one 1.5 DIP line in the theme's soft focus colour, hugging the button's own
    /// corners, instead of WinUI's 2 DIP white + 1 DIP black frame (which read as a chalky glow around the sidebar and tab buttons).
    /// </summary>
    public static void CalmFocus(FrameworkElement c)
    {
        c.FocusVisualPrimaryThickness = new Thickness(1.5);
        c.FocusVisualSecondaryThickness = new Thickness(0);
        c.FocusVisualMargin = new Thickness(0);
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

    /// <summary>A shell-height (36 DIP) button that widens cleanly for a count badge (e.g. comments).</summary>
    public static T ShellPill<T>(T c) where T : Control
    {
        Subtle(c);
        c.Height = c.MinHeight = c.MaxHeight = ShellSize;
        c.MinWidth = ShellSize;
        c.Padding = new Thickness(10, 0, 10, 0);
        return c;
    }

    /// <summary>A lightweight inline breadcrumb link: 26 DIP height, no frame, subtle fill on hover and press.</summary>
    public static T BreadcrumbLink<T>(T c) where T : Control
    {
        c.MinWidth = 0;
        c.MinHeight = 0;
        c.Height = 26;
        c.MaxWidth = 180;
        c.Padding = new Thickness(6, 0, 6, 0);
        c.CornerRadius = Radius;
        c.BorderThickness = new Thickness(0);
        c.VerticalAlignment = VerticalAlignment.Center;
        c.VerticalContentAlignment = VerticalAlignment.Center;
        c.HorizontalContentAlignment = HorizontalAlignment.Left;
        c.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        foreach (var state in new[] { "", "PointerOver", "Pressed", "Disabled" })
            c.Resources["HyperlinkButtonBorderBrush" + state] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        c.Resources["HyperlinkButtonBackground"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        c.Resources["HyperlinkButtonBackgroundDisabled"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        foreach (var (theme, dark) in new[] { ("Light", false), ("Dark", true) })
        {
            var d = c.Resources.ThemeDictionaries.TryGetValue(theme, out var existing) && existing is ResourceDictionary rd
                ? rd : (ResourceDictionary)(c.Resources.ThemeDictionaries[theme] = new ResourceDictionary());
            d["HyperlinkButtonBackgroundPointerOver"] = PageSurface.ThemeBrush("SubtleFillColorSecondaryBrush", dark);
            d["HyperlinkButtonBackgroundPressed"] = PageSurface.ThemeBrush("SubtleFillColorTertiaryBrush", dark);
            d["HyperlinkButtonForeground"] = PageSurface.ThemeBrush("TextFillColorSecondaryBrush", dark);
            d["HyperlinkButtonForegroundPointerOver"] = PageSurface.ThemeBrush("TextFillColorPrimaryBrush", dark);
            d["HyperlinkButtonForegroundPressed"] = PageSurface.ThemeBrush("TextFillColorSecondaryBrush", dark);
        }
        CalmFocus(c);
        HoverTransition(c);
        return c;
    }

    /// <summary>
    /// A button that is itself a plate (the sidebar's search field): the matte plate fill and hairline of the sidebar's plates
    /// (<c>KernoPlateFill</c> / <c>KernoPlateStroke</c>), 8 DIP corners; hover and press only shift the fill's tone — the edge never
    /// lights up.
    /// </summary>
    public static T Plate<T>(T c) where T : Control
    {
        c.CornerRadius = new CornerRadius(8);
        c.BorderThickness = new Thickness(1);
        // per theme, so the plate follows the theme the window shows (Kerno's own light / dark choice), not only the app's
        foreach (var theme in new[] { "Light", "Dark" })
        {
            if (!Application.Current.Resources.ThemeDictionaries.TryGetValue(theme, out var o) || o is not ResourceDictionary app) continue;
            var d = new ResourceDictionary();
            foreach (var state in new[] { "", "PointerOver", "Pressed", "Disabled" }) d["ButtonBorderBrush" + state] = app["KernoPlateStroke"];
            d["ButtonBackground"] = app["KernoPlateFill"];
            d["ButtonBackgroundDisabled"] = app["KernoPlateFill"];
            d["ButtonBackgroundPointerOver"] = app["KernoPlateFillHover"];
            d["ButtonBackgroundPressed"] = app["KernoPlateFillHover"];
            c.Resources.ThemeDictionaries[theme] = d;
        }
        CalmFocus(c);
        HoverTransition(c);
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
                    ? new BrushTransition { Duration = Services.AnimationConfigService.Duration(Kerno.Core.Theming.MotionTokens.HoverMs) } : null;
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
