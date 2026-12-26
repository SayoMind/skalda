using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Skalda.UI.WinUI.Helpers;

/// <summary>
/// One look for every toolbar control in the app: exactly 32 DIPs high, centred on one axis, a flat transparent
/// background at rest and a soft rounded (6 DIP) fill on hover. The primary action keeps the accent fill at the same
/// height and radius. Use <c>h:Toolbar.Kind="Subtle"</c> (or "Accent") in XAML, or <see cref="Subtle"/> from code.
/// </summary>
public static class Toolbar
{
    public const double Height = 32;
    public static readonly CornerRadius Radius = new(Skalda.Core.Theming.CoverGeometry.ShellInnerCornerRadius);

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

    private static readonly DependencyProperty ThemeHookedProperty = DependencyProperty.RegisterAttached(
        "ThemeHooked", typeof(bool), typeof(Toolbar), new PropertyMetadata(false));

    private static readonly DependencyProperty AccentHookedProperty = DependencyProperty.RegisterAttached(
        "AccentHooked", typeof(bool), typeof(Toolbar), new PropertyMetadata(false));

    private static readonly DependencyProperty HoverHookedProperty = DependencyProperty.RegisterAttached(
        "HoverHooked", typeof(bool), typeof(Toolbar), new PropertyMetadata(false));

    private static readonly DependencyProperty HasCustomSurfaceProperty = DependencyProperty.RegisterAttached(
        "HasCustomSurface", typeof(bool), typeof(Toolbar), new PropertyMetadata(false));

    private static void FixHeight(Control c)
    {
        c.Height = Height;
        c.MinHeight = Height;
        c.MaxHeight = Height;
        c.VerticalAlignment = VerticalAlignment.Center;
        c.VerticalContentAlignment = VerticalAlignment.Center;
        c.CornerRadius = Radius;
    }

    private static void EnsureThemeHooked(Control c, bool isPlate = false, bool isBreadcrumb = false)
    {
        if ((bool)c.GetValue(ThemeHookedProperty)) return;
        c.SetValue(ThemeHookedProperty, true);
        void Apply()
        {
            if ((bool)c.GetValue(HasCustomSurfaceProperty)) return;
            var dark = ThemeResolver.IsEffectiveDark(c);
            if (isBreadcrumb)
            {
                c.Foreground = ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);
                return;
            }
            ThemeResolver.RestoreThemedSurface(c, dark);
            if (isPlate)
                ApplyPlateDictionaries(c, dark);
        }
        c.Loaded += (_, _) => Apply();
        c.ActualThemeChanged += (_, _) => Apply();
    }

    /// <summary>Applies an explicit WCAG-adaptive foreground/hover/pressed palette to a chrome or page button.</summary>
    public static void SetCustomSurface(Control c, Skalda.Core.Theming.AdaptiveControlPalette palette, bool useSecondaryRest = false)
    {
        c.SetValue(HasCustomSurfaceProperty, true);
        ThemeResolver.ApplyCustomSurface(c, palette, useSecondaryRest: useSecondaryRest);
    }

    /// <summary>Clears any custom colored surface override so the control tracks standard Light/Dark themes again.</summary>
    public static void ClearCustomSurface(Control c, bool dark)
    {
        c.SetValue(HasCustomSurfaceProperty, false);
        ThemeResolver.RestoreThemedSurface(c, dark);
    }

    /// <summary>Forces a standard Toolbar control to refresh its resting/hover brushes for the given theme.</summary>
    public static void RefreshTheme(Control c, bool dark)
    {
        if ((bool)c.GetValue(HasCustomSurfaceProperty)) return;
        var kind = GetKind(c);
        if (kind == "Accent")
        {
            ApplyAccentContrast(c);
            return;
        }
        if (kind == "Breadcrumb")
        {
            c.Foreground = ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);
            return;
        }
        ThemeResolver.RestoreThemedSurface(c, dark);
        if (kind == "Plate")
            ApplyPlateDictionaries(c, dark);
    }

    /// <summary>A flat toolbar button: transparent at rest, rounded subtle fill on hover and press.</summary>
    public static T Subtle<T>(T c) where T : Control
    {
        if (c is Button b && b.ReadLocalValue(FrameworkElement.StyleProperty) != DependencyProperty.UnsetValue)
            b.ClearValue(FrameworkElement.StyleProperty);
        foreach (var k in AccentResourceKeys)
            c.Resources.Remove(k);
        foreach (var theme in new[] { "Light", "Dark" })
        {
            if (c.Resources.ThemeDictionaries.TryGetValue(theme, out var existing) && existing is ResourceDictionary rd)
                foreach (var k in AccentResourceKeys) rd.Remove(k);
        }
        FixHeight(c);
        c.MinWidth = Height;
        c.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        c.BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        c.BorderThickness = new Thickness(0);
        c.BackgroundSizing = BackgroundSizing.InnerBorderEdge;
        if (c.Padding == default || c.Padding == new Thickness(11, 5, 11, 6)) c.Padding = new Thickness(8, 0, 8, 0);
        foreach (var state in new[] { "", "PointerOver", "Pressed", "Disabled" })
        {
            c.Resources["ButtonBorderBrush" + state] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            c.Resources["ButtonRevealBorderBrush" + state] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            c.Resources["ButtonRevealBackground" + state] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        }
        c.Resources["ControlElevationBorderBrush"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        c.Resources["RevealBorderBrush"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        c.Resources["ButtonBackground"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        c.Resources["ButtonBackgroundDisabled"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        foreach (var (theme, dark) in new[] { ("Light", false), ("Dark", true) })
        {
            var d = c.Resources.ThemeDictionaries.TryGetValue(theme, out var existing) && existing is ResourceDictionary rd
                ? rd : (ResourceDictionary)(c.Resources.ThemeDictionaries[theme] = new ResourceDictionary());
            d["ButtonBackground"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            d["ButtonBackgroundDisabled"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            d["ControlElevationBorderBrush"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            foreach (var state in new[] { "", "PointerOver", "Pressed", "Disabled" })
                d["ButtonBorderBrush" + state] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            d["ButtonBackgroundPointerOver"] = ThemeResolver.Brush("SubtleFillColorSecondaryBrush", dark);
            d["ButtonBackgroundPressed"] = ThemeResolver.Brush("SubtleFillColorTertiaryBrush", dark);
            d["ButtonForeground"] = ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
            d["ButtonForegroundPointerOver"] = ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
            d["ButtonForegroundPressed"] = ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);
            d["ButtonForegroundDisabled"] = ThemeResolver.Brush("TextFillColorDisabledBrush", dark);
        }
        c.Foreground = ThemeResolver.Brush("TextFillColorPrimaryBrush", ThemeResolver.IsDark);
        EnsureThemeHooked(c);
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
        HookShellHoverMicroMotion(c);
        return c;
    }

    private static readonly DependencyProperty ShellMotionHookedProperty = DependencyProperty.RegisterAttached(
        "ShellMotionHooked", typeof(bool), typeof(Toolbar), new PropertyMetadata(false));

    private static void HookShellHoverMicroMotion(Control c)
    {
        if ((bool)c.GetValue(ShellMotionHookedProperty)) return;
        c.SetValue(ShellMotionHookedProperty, true);
        void AnimateScale(float toScale, double ms)
        {
            if (c.XamlRoot is null) return;
            try
            {
                var target = c is ContentControl { Content: UIElement inner } ? inner : c;
                var v = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(target);
                if (!Services.AnimationConfigService.IsEnabled)
                {
                    v.StopAnimation("Scale");
                    v.Scale = System.Numerics.Vector3.One;
                    return;
                }
                var comp = v.Compositor;
                v.StartAnimation("CenterPoint", comp.CreateExpressionAnimation("Vector3(this.Target.Size.X * 0.5, this.Target.Size.Y * 0.5, 0)"));
                var anim = comp.CreateVector3KeyFrameAnimation();
                var (x1, y1, x2, y2) = Skalda.Core.Theming.MotionTokens.Decelerate;
                anim.InsertKeyFrame(1f, new System.Numerics.Vector3(toScale, toScale, 1f),
                    comp.CreateCubicBezierEasingFunction(new System.Numerics.Vector2((float)x1, (float)y1), new System.Numerics.Vector2((float)x2, (float)y2)));
                anim.Duration = Services.AnimationConfigService.Duration(ms);
                v.StartAnimation("Scale", anim);
            }
            catch (Exception) { }
        }
        c.PointerEntered += (_, _) => { if (c.IsEnabled) AnimateScale(1.06f, 150); };
        c.PointerExited += (_, _) => AnimateScale(1.0f, 130);
        c.PointerPressed += (_, _) => { if (c.IsEnabled) AnimateScale(0.95f, 90); };
        c.PointerReleased += (_, _) => AnimateScale(c.IsEnabled ? 1.06f : 1.0f, 130);
        c.PointerCanceled += (_, _) => AnimateScale(1.0f, 120);
        c.IsEnabledChanged += (_, _) => { if (!c.IsEnabled) AnimateScale(1.0f, 90); };
        c.Unloaded += (_, _) => AnimateScale(1.0f, 0);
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
            d["HyperlinkButtonBackgroundPointerOver"] = ThemeResolver.Brush("SubtleFillColorSecondaryBrush", dark);
            d["HyperlinkButtonBackgroundPressed"] = ThemeResolver.Brush("SubtleFillColorTertiaryBrush", dark);
            d["HyperlinkButtonForeground"] = ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);
            d["HyperlinkButtonForegroundPointerOver"] = ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
            d["HyperlinkButtonForegroundPressed"] = ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);
            d["HyperlinkButtonForegroundDisabled"] = ThemeResolver.Brush("TextFillColorDisabledBrush", dark);
        }
        c.Foreground = ThemeResolver.Brush("TextFillColorSecondaryBrush", ThemeResolver.IsDark);
        EnsureThemeHooked(c, isBreadcrumb: true);
        CalmFocus(c);
        HoverTransition(c);
        return c;
    }

    /// <summary>
    /// A matte plate button (ShellCornerRadius = 10 DIP corners, zero specular border glow); hover and press subtly shift fill opacity.
    /// </summary>
    public static T Plate<T>(T c) where T : Control
    {
        c.CornerRadius = new CornerRadius(Skalda.Core.Theming.CoverGeometry.ShellCornerRadius);
        c.BorderThickness = new Thickness(0);
        c.Resources["ControlElevationBorderBrush"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        foreach (var state in new[] { "", "PointerOver", "Pressed", "Disabled" })
            c.Resources["ButtonBorderBrush" + state] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        foreach (var (theme, dark) in new[] { ("Light", false), ("Dark", true) })
        {
            var d = c.Resources.ThemeDictionaries.TryGetValue(theme, out var existing) && existing is ResourceDictionary rd
                ? rd : (ResourceDictionary)(c.Resources.ThemeDictionaries[theme] = new ResourceDictionary());
            d["ButtonBackground"] = ThemeResolver.Brush("SkaldaPlateFill", dark);
            d["ButtonBackgroundDisabled"] = ThemeResolver.Brush("SkaldaPlateFill", dark);
            d["ButtonBackgroundPointerOver"] = ThemeResolver.Brush("SkaldaPlateFillHover", dark);
            d["ButtonBackgroundPressed"] = ThemeResolver.Brush("SkaldaPlateFillHover", dark);
            d["ButtonForeground"] = ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
            d["ButtonForegroundPointerOver"] = ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
            d["ButtonForegroundPressed"] = ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);
            d["ButtonForegroundDisabled"] = ThemeResolver.Brush("TextFillColorDisabledBrush", dark);
        }
        ApplyPlateDictionaries(c, ThemeResolver.IsDark);
        EnsureThemeHooked(c, isPlate: true);
        CalmFocus(c);
        HoverTransition(c);
        return c;
    }

    private static void ApplyPlateDictionaries(Control c, bool dark)
    {
        c.Resources["ButtonBackground"] = ThemeResolver.Brush("SkaldaPlateFill", dark);
        c.Resources["ButtonBackgroundDisabled"] = ThemeResolver.Brush("SkaldaPlateFill", dark);
        c.Resources["ButtonBackgroundPointerOver"] = ThemeResolver.Brush("SkaldaPlateFillHover", dark);
        c.Resources["ButtonBackgroundPressed"] = ThemeResolver.Brush("SkaldaPlateFillHover", dark);
        c.Background = ThemeResolver.Brush("SkaldaPlateFill", dark);
    }

    private static readonly string[] AccentResourceKeys =
    [
        "AccentButtonBackground", "AccentButtonBackgroundPointerOver", "AccentButtonBackgroundPressed",
        "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed",
    ];

    /// <summary>The primary action: accent fill, same height and radius as everything around it, with WCAG AA foreground contrast.</summary>
    public static T Accent<T>(T c) where T : Control
    {
        if (c is Button b && Application.Current.Resources.TryGetValue("AccentButtonStyle", out var style)) b.Style = (Style)style;
        FixHeight(c);
        c.MinWidth = Height;
        c.Padding = new Thickness(12, 0, 12, 0);
        ApplyAccentContrast(c);
        if (!(bool)c.GetValue(AccentHookedProperty))
        {
            c.SetValue(AccentHookedProperty, true);
            c.Loaded += (_, _) => { if (GetKind(c) is null or "Accent") ApplyAccentContrast(c); };
            c.ActualThemeChanged += (_, _) =>
            {
                if (GetKind(c) is not (null or "Accent")) return;
                ApplyAccentContrast(c);
                c.DispatcherQueue?.TryEnqueue(() => { if (GetKind(c) is null or "Accent") ApplyAccentContrast(c); });
            };
        }
        HoverTransition(c);
        return c;
    }

    /// <summary>Applies Concept A warm accent fill and guaranteed WCAG AA ink across Light &amp; Dark themes.</summary>
    internal static void ApplyAccentContrast(Control c)
    {
        var dark = ThemeResolver.IsEffectiveDark(c);
        var bgColor = ThemeResolver.ColorValue("AccentFillColorDefaultBrush", dark);
        var hoverColor = ThemeResolver.ColorValue("AccentFillColorSecondaryBrush", dark);
        var pressColor = ThemeResolver.ColorValue("AccentFillColorTertiaryBrush", dark);
        var bgBrush = new SolidColorBrush(bgColor);
        var bg = new Skalda.Core.Theming.Rgb(bgColor.R, bgColor.G, bgColor.B);
        var ink = Skalda.Core.Theming.AdaptiveContrastEngine.SelectBestInk([bg]);
        var fg = new SolidColorBrush(Windows.UI.Color.FromArgb(255, ink.R, ink.G, ink.B));
        c.Background = bgBrush;
        c.BorderBrush = new SolidColorBrush(bgColor);
        c.Foreground = fg;
        c.Resources["AccentButtonBackground"] = new SolidColorBrush(bgColor);
        c.Resources["AccentButtonBackgroundPointerOver"] = new SolidColorBrush(hoverColor);
        c.Resources["AccentButtonBackgroundPressed"] = new SolidColorBrush(pressColor);
        c.Resources["AccentButtonBorderBrush"] = new SolidColorBrush(bgColor);
        c.Resources["AccentButtonBorderBrushPointerOver"] = new SolidColorBrush(hoverColor);
        c.Resources["AccentButtonBorderBrushPressed"] = new SolidColorBrush(pressColor);
        c.Resources["AccentButtonForeground"] = ThemeResolver.CloneBrush(fg);
        c.Resources["AccentButtonForegroundPointerOver"] = ThemeResolver.CloneBrush(fg);
        c.Resources["AccentButtonForegroundPressed"] = ThemeResolver.CloneBrush(fg);

        foreach (var (themeName, isDark) in new[] { ("Light", false), ("Dark", true) })
        {
            var tColor = ThemeResolver.ColorValue("AccentFillColorDefaultBrush", isDark);
            var tHover = ThemeResolver.ColorValue("AccentFillColorSecondaryBrush", isDark);
            var tPress = ThemeResolver.ColorValue("AccentFillColorTertiaryBrush", isDark);
            var tInk = Skalda.Core.Theming.AdaptiveContrastEngine.SelectBestInk([new Skalda.Core.Theming.Rgb(tColor.R, tColor.G, tColor.B)]);
            var tFg = new SolidColorBrush(Windows.UI.Color.FromArgb(255, tInk.R, tInk.G, tInk.B));
            var d = c.Resources.ThemeDictionaries.TryGetValue(themeName, out var existing) && existing is ResourceDictionary rd
                ? rd : (ResourceDictionary)(c.Resources.ThemeDictionaries[themeName] = new ResourceDictionary());
            d["AccentButtonBackground"] = new SolidColorBrush(tColor);
            d["AccentButtonBackgroundPointerOver"] = new SolidColorBrush(tHover);
            d["AccentButtonBackgroundPressed"] = new SolidColorBrush(tPress);
            d["AccentButtonBorderBrush"] = new SolidColorBrush(tColor);
            d["AccentButtonBorderBrushPointerOver"] = new SolidColorBrush(tHover);
            d["AccentButtonBorderBrushPressed"] = new SolidColorBrush(tPress);
            d["AccentButtonForeground"] = ThemeResolver.CloneBrush(tFg);
            d["AccentButtonForegroundPointerOver"] = ThemeResolver.CloneBrush(tFg);
            d["AccentButtonForegroundPressed"] = ThemeResolver.CloneBrush(tFg);
        }
        ThemeResolver.PropagateIconForeground(c, fg);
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
        if ((bool)c.GetValue(HoverHookedProperty)) return;
        c.SetValue(HoverHookedProperty, true);
        c.Loaded += (_, _) =>
        {
            if (Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(c) == 0) return;
            if (FindPresenter(c) is { } presenter)
                presenter.BackgroundTransition = Services.AnimationConfigService.IsEnabled
                    ? new BrushTransition { Duration = Services.AnimationConfigService.Duration(Skalda.Core.Theming.MotionTokens.HoverMs) } : null;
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
