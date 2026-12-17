using Skalda.Core.Theming;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Skalda.UI.WinUI.Helpers;

/// <summary>
/// Central Light/Dark brush and adaptive-contrast resolver. Never reads startup-frozen unthemed
/// <c>Application.Current.Resources</c> when resolving theme colors, ensuring instant updates when toggling
/// between Light and Dark themes regardless of OS startup theme.
/// </summary>
internal static class ThemeResolver
{
    public static bool IsDark => PageSurface.IsDark;
    public static ElementTheme EffectiveElementTheme => IsDark ? ElementTheme.Dark : ElementTheme.Light;

    /// <summary>
    /// Resolves the effective dark/light state of an element without ever misreading a collapsed or unattached
    /// <see cref="ElementTheme.Default"/> subtree as Light on a Dark OS.
    /// </summary>
    public static bool IsEffectiveDark(FrameworkElement? element = null)
    {
        if (element is null || element.XamlRoot is null) return IsDark;
        if (element.RequestedTheme == ElementTheme.Dark) return true;
        if (element.RequestedTheme == ElementTheme.Light) return false;
        if (element.Visibility == Visibility.Collapsed) return IsDark;
        return element.ActualTheme switch
        {
            ElementTheme.Dark => true,
            ElementTheme.Light => false,
            _ => IsDark,
        };
    }

    public static bool IsEffectiveDark(ElementTheme theme) => theme switch
    {
        ElementTheme.Dark => true,
        ElementTheme.Light => false,
        _ => IsDark,
    };

    private static readonly Dictionary<string, Color> LightColors = new(StringComparer.Ordinal)
    {
        ["TextFillColorPrimaryBrush"] = Color.FromArgb(0xE4, 0x00, 0x00, 0x00),
        ["TextFillColorSecondaryBrush"] = Color.FromArgb(0x9E, 0x00, 0x00, 0x00),
        ["TextFillColorTertiaryBrush"] = Color.FromArgb(0x72, 0x00, 0x00, 0x00),
        ["TextFillColorDisabledBrush"] = Color.FromArgb(0x5C, 0x00, 0x00, 0x00),
        ["TextControlForeground"] = Color.FromArgb(0xE4, 0x00, 0x00, 0x00),
        ["TextControlForegroundPointerOver"] = Color.FromArgb(0xE4, 0x00, 0x00, 0x00),
        ["TextControlForegroundFocused"] = Color.FromArgb(0xE4, 0x00, 0x00, 0x00),
        ["TextControlPlaceholderForeground"] = Color.FromArgb(0x9E, 0x00, 0x00, 0x00),
        ["TextControlPlaceholderForegroundPointerOver"] = Color.FromArgb(0x9E, 0x00, 0x00, 0x00),
        ["TextControlPlaceholderForegroundFocused"] = Color.FromArgb(0x9E, 0x00, 0x00, 0x00),
        ["ButtonForeground"] = Color.FromArgb(0xE4, 0x00, 0x00, 0x00),
        ["ButtonForegroundPointerOver"] = Color.FromArgb(0xE4, 0x00, 0x00, 0x00),
        ["ButtonForegroundPressed"] = Color.FromArgb(0x9E, 0x00, 0x00, 0x00),
        ["ButtonForegroundDisabled"] = Color.FromArgb(0x5C, 0x00, 0x00, 0x00),
        ["ButtonBackgroundPointerOver"] = Color.FromArgb(0x09, 0x00, 0x00, 0x00),
        ["ButtonBackgroundPressed"] = Color.FromArgb(0x06, 0x00, 0x00, 0x00),
        ["HyperlinkButtonForeground"] = Color.FromArgb(0x9E, 0x00, 0x00, 0x00),
        ["HyperlinkButtonForegroundPointerOver"] = Color.FromArgb(0xE4, 0x00, 0x00, 0x00),
        ["HyperlinkButtonForegroundPressed"] = Color.FromArgb(0x9E, 0x00, 0x00, 0x00),
        ["HyperlinkButtonForegroundDisabled"] = Color.FromArgb(0x5C, 0x00, 0x00, 0x00),
        ["HyperlinkButtonBackgroundPointerOver"] = Color.FromArgb(0x09, 0x00, 0x00, 0x00),
        ["HyperlinkButtonBackgroundPressed"] = Color.FromArgb(0x06, 0x00, 0x00, 0x00),
        ["CardBackgroundFillColorDefaultBrush"] = Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF),
        ["LayerFillColorDefaultBrush"] = Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF),
        ["SubtleFillColorSecondaryBrush"] = Color.FromArgb(0x09, 0x00, 0x00, 0x00),
        ["SubtleFillColorTertiaryBrush"] = Color.FromArgb(0x06, 0x00, 0x00, 0x00),
        ["ControlFillColorDefaultBrush"] = Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF),
        ["ControlAltFillColorSecondaryBrush"] = Color.FromArgb(0x06, 0x00, 0x00, 0x00),
        ["CardStrokeColorDefaultBrush"] = Color.FromArgb(0x0F, 0x00, 0x00, 0x00),
        ["SurfaceStrokeColorDefaultBrush"] = Color.FromArgb(0x66, 0x75, 0x75, 0x75),
        ["DividerStrokeColorDefaultBrush"] = Color.FromArgb(0x0F, 0x00, 0x00, 0x00),
        ["SmokeFillColorDefaultBrush"] = Color.FromArgb(0x58, 0x00, 0x00, 0x00),
        ["SystemFillColorCriticalBrush"] = Color.FromArgb(0xFF, 0xC4, 0x2B, 0x1C),
        ["SystemFillColorSuccessBrush"] = Color.FromArgb(0xFF, 0x0F, 0x7B, 0x0F),
        ["AccentFillColorDefaultBrush"] = Color.FromArgb(0xFF, 0x00, 0x5F, 0xB8),
        ["AccentFillColorSelectedTextBackgroundBrush"] = Color.FromArgb(0xFF, 0x00, 0x78, 0xD4),
        ["TextOnAccentFillColorPrimaryBrush"] = Colors.White,
        ["TreeViewItemBackground"] = Colors.Transparent,
        ["SkaldaPageBackground"] = Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF),
        ["SkaldaSettingsContentBackground"] = Color.FromArgb(0xFF, 0xF9, 0xF9, 0xF9),
        ["SkaldaSheetRimBrush"] = Color.FromArgb(0x12, 0x00, 0x00, 0x00),
        ["SkaldaPlateFill"] = Color.FromArgb(0x09, 0x00, 0x00, 0x00),
        ["SkaldaPlateFillHover"] = Color.FromArgb(0x12, 0x00, 0x00, 0x00),
        ["SkaldaPlateStroke"] = Color.FromArgb(0x0F, 0x00, 0x00, 0x00),
        ["SkaldaShellPlateBackground"] = Color.FromArgb(0xAD, 0xDF, 0xE4, 0xEC),
        ["SkaldaBlockHoverBrush"] = Color.FromArgb(0x09, 0x00, 0x00, 0x00),
    };

    private static readonly Dictionary<string, Color> DarkColors = new(StringComparer.Ordinal)
    {
        ["TextFillColorPrimaryBrush"] = Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF),
        ["TextFillColorSecondaryBrush"] = Color.FromArgb(0xC5, 0xFF, 0xFF, 0xFF),
        ["TextFillColorTertiaryBrush"] = Color.FromArgb(0x87, 0xFF, 0xFF, 0xFF),
        ["TextFillColorDisabledBrush"] = Color.FromArgb(0x5D, 0xFF, 0xFF, 0xFF),
        ["TextControlForeground"] = Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF),
        ["TextControlForegroundPointerOver"] = Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF),
        ["TextControlForegroundFocused"] = Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF),
        ["TextControlPlaceholderForeground"] = Color.FromArgb(0xC5, 0xFF, 0xFF, 0xFF),
        ["TextControlPlaceholderForegroundPointerOver"] = Color.FromArgb(0xC5, 0xFF, 0xFF, 0xFF),
        ["TextControlPlaceholderForegroundFocused"] = Color.FromArgb(0xC5, 0xFF, 0xFF, 0xFF),
        ["ButtonForeground"] = Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF),
        ["ButtonForegroundPointerOver"] = Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF),
        ["ButtonForegroundPressed"] = Color.FromArgb(0xC5, 0xFF, 0xFF, 0xFF),
        ["ButtonForegroundDisabled"] = Color.FromArgb(0x5D, 0xFF, 0xFF, 0xFF),
        ["ButtonBackgroundPointerOver"] = Color.FromArgb(0x0F, 0xFF, 0xFF, 0xFF),
        ["ButtonBackgroundPressed"] = Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF),
        ["HyperlinkButtonForeground"] = Color.FromArgb(0xC5, 0xFF, 0xFF, 0xFF),
        ["HyperlinkButtonForegroundPointerOver"] = Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF),
        ["HyperlinkButtonForegroundPressed"] = Color.FromArgb(0xC5, 0xFF, 0xFF, 0xFF),
        ["HyperlinkButtonForegroundDisabled"] = Color.FromArgb(0x5D, 0xFF, 0xFF, 0xFF),
        ["HyperlinkButtonBackgroundPointerOver"] = Color.FromArgb(0x0F, 0xFF, 0xFF, 0xFF),
        ["HyperlinkButtonBackgroundPressed"] = Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF),
        ["CardBackgroundFillColorDefaultBrush"] = Color.FromArgb(0xFF, 0x2D, 0x2D, 0x2D),
        ["LayerFillColorDefaultBrush"] = Color.FromArgb(0xFF, 0x1F, 0x1F, 0x1F),
        ["SubtleFillColorSecondaryBrush"] = Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF),
        ["SubtleFillColorTertiaryBrush"] = Color.FromArgb(0x0C, 0xFF, 0xFF, 0xFF),
        ["ControlFillColorDefaultBrush"] = Color.FromArgb(0xFF, 0x35, 0x35, 0x35),
        ["ControlFillColorSecondaryBrush"] = Color.FromArgb(0xFF, 0x3D, 0x3D, 0x3D),
        ["ControlAltFillColorSecondaryBrush"] = Color.FromArgb(0x22, 0x00, 0x00, 0x00),
        ["CardStrokeColorDefaultBrush"] = Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF),
        ["SurfaceStrokeColorDefaultBrush"] = Color.FromArgb(0x66, 0x75, 0x75, 0x75),
        ["DividerStrokeColorDefaultBrush"] = Color.FromArgb(0x15, 0xFF, 0xFF, 0xFF),
        ["SmokeFillColorDefaultBrush"] = Color.FromArgb(0x78, 0x00, 0x00, 0x00),
        ["SystemFillColorCriticalBrush"] = Color.FromArgb(0xFF, 0xFF, 0x99, 0xA4),
        ["SystemFillColorSuccessBrush"] = Color.FromArgb(0xFF, 0x6C, 0xCB, 0x5F),
        ["AccentFillColorDefaultBrush"] = Color.FromArgb(0xFF, 0x60, 0xCD, 0xFF),
        ["AccentFillColorSelectedTextBackgroundBrush"] = Color.FromArgb(0xFF, 0x00, 0x78, 0xD4),
        ["TextOnAccentFillColorPrimaryBrush"] = Colors.Black,
        ["TreeViewItemBackground"] = Colors.Transparent,
        ["SkaldaPageBackground"] = Color.FromArgb(0xFF, 0x1E, 0x1E, 0x1E),
        ["SkaldaSettingsContentBackground"] = Color.FromArgb(0xFF, 0x24, 0x24, 0x24),
        ["SkaldaSheetRimBrush"] = Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF),
        ["SkaldaPlateFill"] = Color.FromArgb(0x0B, 0xFF, 0xFF, 0xFF),
        ["SkaldaPlateFillHover"] = Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF),
        ["SkaldaPlateStroke"] = Color.FromArgb(0x0F, 0xFF, 0xFF, 0xFF),
        ["SkaldaShellPlateBackground"] = Color.FromArgb(0xAD, 0x22, 0x26, 0x30),
        ["SkaldaBlockHoverBrush"] = Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF),
    };

    public static Brush CloneBrush(Brush brush) =>
        brush is SolidColorBrush scb ? new SolidColorBrush(scb.Color) : brush;

    public static Brush Brush(string key, bool dark)
    {
        var tokens = dark ? DarkColors : LightColors;
        if (tokens.TryGetValue(key, out var c))
            return new SolidColorBrush(c);
        if (TryLookup(key, dark, out var found))
            return CloneBrush(found);
        return Application.Current?.Resources.TryGetValue(key, out var v) == true && v is Brush b
            ? CloneBrush(b) : new SolidColorBrush(Colors.Transparent);
    }

    public static Brush Brush(string key, FrameworkElement? context = null) =>
        Brush(key, IsEffectiveDark(context));

    public static Color ColorValue(string key, bool dark)
    {
        if (Brush(key, dark) is SolidColorBrush scb) return scb.Color;
        var fallbacks = dark ? DarkColors : LightColors;
        return fallbacks.TryGetValue(key, out var c) ? c : Colors.Transparent;
    }

    public static Color ToColor(Rgb c, byte alpha = 255) => Color.FromArgb(alpha, c.R, c.G, c.B);
    public static SolidColorBrush ToBrush(Rgb c, byte alpha = 255) => new(ToColor(c, alpha));
    public static Rgb ToRgb(Color c) => new(c.R, c.G, c.B);

    /// <summary>Synchronizes a flyout/popup visual tree with the active Light/Dark theme before opening.</summary>
    public static void SyncFlyoutTheme(FlyoutBase flyout, FrameworkElement? owner = null)
    {
        var dark = IsEffectiveDark(owner);
        var theme = dark ? ElementTheme.Dark : ElementTheme.Light;
        if (flyout is Flyout f && f.Content is FrameworkElement content)
            content.RequestedTheme = theme;
        else if (flyout is MenuFlyout mf)
        {
            foreach (var item in mf.Items) item.RequestedTheme = theme;
        }
    }

    /// <summary>Updates theme-specific foreground resources cleanly for a subtle/shell button at rest and on interaction.</summary>
    public static void ApplyCustomSurface(Control c, AdaptiveControlPalette palette, bool applyDisabled = true, bool useSecondaryRest = false)
    {
        var hoverAlpha = (byte)Math.Round(255 * palette.HoverFillAlpha);
        var pressedAlpha = (byte)Math.Round(255 * palette.PressedFillAlpha);

        static void Populate(ResourceDictionary dict, AdaptiveControlPalette p, byte ha, byte pa, bool withDisabled, bool secondaryRest)
        {
            var rest = secondaryRest ? p.SecondaryText : p.Icon;
            var hover = secondaryRest ? p.PrimaryText : p.Icon;
            dict["ButtonForeground"] = ToBrush(rest);
            dict["ButtonForegroundPointerOver"] = ToBrush(hover);
            dict["ButtonForegroundPressed"] = ToBrush(secondaryRest ? p.PrimaryText : p.SecondaryText);
            if (withDisabled) dict["ButtonForegroundDisabled"] = ToBrush(p.SecondaryText, 128);
            dict["ButtonBackgroundPointerOver"] = ToBrush(p.HoverFill, ha);
            dict["ButtonBackgroundPressed"] = ToBrush(p.PressedFill, pa);
        }

        foreach (var dict in ThemeTargets(c))
            Populate(dict, palette, hoverAlpha, pressedAlpha, applyDisabled, useSecondaryRest);
        Populate(c.Resources, palette, hoverAlpha, pressedAlpha, applyDisabled, useSecondaryRest);
        c.Foreground = ToBrush(useSecondaryRest ? palette.SecondaryText : palette.Icon);
    }

    /// <summary>Restores standard Light/Dark theme brushes on a subtle/shell button after removing a colored surface override.</summary>
    public static void RestoreThemedSurface(Control c, bool dark)
    {
        foreach (var key in new[] { "ButtonForeground", "ButtonForegroundPointerOver", "ButtonForegroundPressed", "ButtonForegroundDisabled", "ButtonBackgroundPointerOver", "ButtonBackgroundPressed" })
            c.Resources.Remove(key);

        foreach (var (themeName, isDark) in new[] { ("Light", false), ("Dark", true) })
        {
            var dict = EnsureThemeDict(c, themeName);
            dict["ButtonBackground"] = new SolidColorBrush(Colors.Transparent);
            dict["ButtonBackgroundDisabled"] = new SolidColorBrush(Colors.Transparent);
            dict["ControlElevationBorderBrush"] = new SolidColorBrush(Colors.Transparent);
            foreach (var state in new[] { "", "PointerOver", "Pressed", "Disabled" })
                dict["ButtonBorderBrush" + state] = new SolidColorBrush(Colors.Transparent);
            dict["ButtonForeground"] = Brush("TextFillColorPrimaryBrush", isDark);
            dict["ButtonForegroundPointerOver"] = Brush("TextFillColorPrimaryBrush", isDark);
            dict["ButtonForegroundPressed"] = Brush("TextFillColorSecondaryBrush", isDark);
            dict["ButtonForegroundDisabled"] = Brush("TextFillColorDisabledBrush", isDark);
            dict["ButtonBackgroundPointerOver"] = Brush("SubtleFillColorSecondaryBrush", isDark);
            dict["ButtonBackgroundPressed"] = Brush("SubtleFillColorTertiaryBrush", isDark);
        }
        c.Background = new SolidColorBrush(Colors.Transparent);
        c.BorderBrush = new SolidColorBrush(Colors.Transparent);
        c.BorderThickness = new Thickness(0);
        c.Foreground = Brush("TextFillColorPrimaryBrush", dark);
    }

    private static IEnumerable<ResourceDictionary> ThemeTargets(Control c)
    {
        yield return EnsureThemeDict(c, "Light");
        yield return EnsureThemeDict(c, "Dark");
    }

    private static ResourceDictionary EnsureThemeDict(Control c, string theme) =>
        c.Resources.ThemeDictionaries.TryGetValue(theme, out var existing) && existing is ResourceDictionary rd
            ? rd : (ResourceDictionary)(c.Resources.ThemeDictionaries[theme] = new ResourceDictionary());

    private static bool TryLookup(string key, bool dark, out Brush brush)
    {
        brush = null!;
        if (Application.Current?.Resources is not { } root) return false;
        var theme = dark ? "Dark" : "Light";
        var obj = FindInDict(root, key, theme);
        if (obj is null && dark) obj = FindInDict(root, key, "Default");
        if (obj is Brush b) { brush = b; return true; }
        if (obj is Color c) { brush = new SolidColorBrush(c); return true; }
        return false;
    }

    private static object? FindInDict(ResourceDictionary dict, string key, string theme)
    {
        if (dict.ThemeDictionaries.TryGetValue(theme, out var themed) && themed is ResourceDictionary td && td.TryGetValue(key, out var found))
            return found;
        for (var i = dict.MergedDictionaries.Count - 1; i >= 0; i--)
            if (FindInDict(dict.MergedDictionaries[i], key, theme) is { } m) return m;
        return null;
    }
}
