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
        ["TextFillColorPrimaryBrush"] = Color.FromArgb(0xFF, 0x24, 0x1E, 0x1A),
        ["TextFillColorSecondaryBrush"] = Color.FromArgb(0xFF, 0x63, 0x5A, 0x52),
        ["TextFillColorTertiaryBrush"] = Color.FromArgb(0xFF, 0x7B, 0x70, 0x66),
        ["TextFillColorDisabledBrush"] = Color.FromArgb(0x66, 0x24, 0x1E, 0x1A),
        ["TextControlForeground"] = Color.FromArgb(0xFF, 0x24, 0x1E, 0x1A),
        ["TextControlForegroundPointerOver"] = Color.FromArgb(0xFF, 0x24, 0x1E, 0x1A),
        ["TextControlForegroundFocused"] = Color.FromArgb(0xFF, 0x24, 0x1E, 0x1A),
        ["TextControlPlaceholderForeground"] = Color.FromArgb(0xFF, 0x63, 0x5A, 0x52),
        ["TextControlPlaceholderForegroundPointerOver"] = Color.FromArgb(0xFF, 0x63, 0x5A, 0x52),
        ["TextControlPlaceholderForegroundFocused"] = Color.FromArgb(0xFF, 0x63, 0x5A, 0x52),
        ["ButtonForeground"] = Color.FromArgb(0xFF, 0x24, 0x1E, 0x1A),
        ["ButtonForegroundPointerOver"] = Color.FromArgb(0xFF, 0x24, 0x1E, 0x1A),
        ["ButtonForegroundPressed"] = Color.FromArgb(0xFF, 0x63, 0x5A, 0x52),
        ["ButtonForegroundDisabled"] = Color.FromArgb(0x66, 0x24, 0x1E, 0x1A),
        ["ButtonBackgroundPointerOver"] = Color.FromArgb(0x16, 0x36, 0x2A, 0x20),
        ["ButtonBackgroundPressed"] = Color.FromArgb(0x22, 0x36, 0x2A, 0x20),
        ["HyperlinkButtonForeground"] = Color.FromArgb(0xFF, 0x63, 0x5A, 0x52),
        ["HyperlinkButtonForegroundPointerOver"] = Color.FromArgb(0xFF, 0x24, 0x1E, 0x1A),
        ["HyperlinkButtonForegroundPressed"] = Color.FromArgb(0xFF, 0x63, 0x5A, 0x52),
        ["HyperlinkButtonForegroundDisabled"] = Color.FromArgb(0x66, 0x24, 0x1E, 0x1A),
        ["HyperlinkButtonBackgroundPointerOver"] = Color.FromArgb(0x16, 0x36, 0x2A, 0x20),
        ["HyperlinkButtonBackgroundPressed"] = Color.FromArgb(0x22, 0x36, 0x2A, 0x20),
        ["CardBackgroundFillColorDefaultBrush"] = Color.FromArgb(0xFF, 0xF3, 0xED, 0xE3),
        ["LayerFillColorDefaultBrush"] = Color.FromArgb(0xFF, 0xEF, 0xE8, 0xDC),
        ["SubtleFillColorSecondaryBrush"] = Color.FromArgb(0x16, 0x36, 0x2A, 0x20),
        ["SubtleFillColorTertiaryBrush"] = Color.FromArgb(0x22, 0x36, 0x2A, 0x20),
        ["ControlFillColorDefaultBrush"] = Color.FromArgb(0xFF, 0xF3, 0xED, 0xE3),
        ["ControlAltFillColorSecondaryBrush"] = Color.FromArgb(0xFF, 0xEF, 0xE8, 0xDC),
        ["CardStrokeColorDefaultBrush"] = Color.FromArgb(0x1A, 0x36, 0x2A, 0x20),
        ["SurfaceStrokeColorDefaultBrush"] = Color.FromArgb(0x24, 0x36, 0x2A, 0x20),
        ["DividerStrokeColorDefaultBrush"] = Color.FromArgb(0x1A, 0x36, 0x2A, 0x20),
        ["SmokeFillColorDefaultBrush"] = Color.FromArgb(0x52, 0x14, 0x11, 0x0F),
        ["SystemFillColorCriticalBrush"] = Color.FromArgb(0xFF, 0xB7, 0x44, 0x43),
        ["SystemFillColorCautionBrush"] = Color.FromArgb(0xFF, 0x94, 0x5F, 0x00),
        ["SystemFillColorSuccessBrush"] = Color.FromArgb(0xFF, 0x2A, 0x79, 0x46),
        ["AccentFillColorDefaultBrush"] = Color.FromArgb(0xFF, 0xB3, 0x43, 0x4E),
        ["AccentFillColorSecondaryBrush"] = Color.FromArgb(0xFF, 0xA1, 0x3A, 0x44),
        ["AccentFillColorTertiaryBrush"] = Color.FromArgb(0xFF, 0x8F, 0x31, 0x3B),
        ["AccentFillColorSelectedTextBackgroundBrush"] = Color.FromArgb(0xFF, 0xB3, 0x43, 0x4E),
        ["TextOnAccentFillColorPrimaryBrush"] = Color.FromArgb(0xFF, 0xFA, 0xF7, 0xF1),
        ["TreeViewItemBackground"] = Colors.Transparent,
        ["SkaldaPageBackground"] = Color.FromArgb(0xFF, 0xFA, 0xF7, 0xF1),
        ["SkaldaSettingsContentBackground"] = Color.FromArgb(0xFF, 0xF3, 0xED, 0xE3),
        ["SkaldaSheetRimBrush"] = Color.FromArgb(0x14, 0x36, 0x2A, 0x20),
        ["SkaldaPlateFill"] = Color.FromArgb(0x12, 0x36, 0x2A, 0x20),
        ["SkaldaPlateFillHover"] = Color.FromArgb(0x1D, 0x36, 0x2A, 0x20),
        ["SkaldaPlateStroke"] = Color.FromArgb(0x1A, 0x36, 0x2A, 0x20),
        ["SkaldaShellPlateBackground"] = Color.FromArgb(0xD6, 0xE1, 0xD8, 0xCB),
        ["SkaldaBlockHoverBrush"] = Color.FromArgb(0x0D, 0x36, 0x2A, 0x20),
    };

    private static readonly Dictionary<string, Color> DarkColors = new(StringComparer.Ordinal)
    {
        ["TextFillColorPrimaryBrush"] = Color.FromArgb(0xFF, 0xED, 0xE6, 0xDC),
        ["TextFillColorSecondaryBrush"] = Color.FromArgb(0xFF, 0xB2, 0xA8, 0x9C),
        ["TextFillColorTertiaryBrush"] = Color.FromArgb(0xFF, 0x96, 0x8C, 0x81),
        ["TextFillColorDisabledBrush"] = Color.FromArgb(0x66, 0xED, 0xE6, 0xDC),
        ["TextControlForeground"] = Color.FromArgb(0xFF, 0xED, 0xE6, 0xDC),
        ["TextControlForegroundPointerOver"] = Color.FromArgb(0xFF, 0xED, 0xE6, 0xDC),
        ["TextControlForegroundFocused"] = Color.FromArgb(0xFF, 0xED, 0xE6, 0xDC),
        ["TextControlPlaceholderForeground"] = Color.FromArgb(0xFF, 0xB2, 0xA8, 0x9C),
        ["TextControlPlaceholderForegroundPointerOver"] = Color.FromArgb(0xFF, 0xB2, 0xA8, 0x9C),
        ["TextControlPlaceholderForegroundFocused"] = Color.FromArgb(0xFF, 0xB2, 0xA8, 0x9C),
        ["ButtonForeground"] = Color.FromArgb(0xFF, 0xED, 0xE6, 0xDC),
        ["ButtonForegroundPointerOver"] = Color.FromArgb(0xFF, 0xED, 0xE6, 0xDC),
        ["ButtonForegroundPressed"] = Color.FromArgb(0xFF, 0xB2, 0xA8, 0x9C),
        ["ButtonForegroundDisabled"] = Color.FromArgb(0x66, 0xED, 0xE6, 0xDC),
        ["ButtonBackgroundPointerOver"] = Color.FromArgb(0x1B, 0xF5, 0xE7, 0xD4),
        ["ButtonBackgroundPressed"] = Color.FromArgb(0x28, 0xF5, 0xE7, 0xD4),
        ["HyperlinkButtonForeground"] = Color.FromArgb(0xFF, 0xB2, 0xA8, 0x9C),
        ["HyperlinkButtonForegroundPointerOver"] = Color.FromArgb(0xFF, 0xED, 0xE6, 0xDC),
        ["HyperlinkButtonForegroundPressed"] = Color.FromArgb(0xFF, 0xB2, 0xA8, 0x9C),
        ["HyperlinkButtonForegroundDisabled"] = Color.FromArgb(0x66, 0xED, 0xE6, 0xDC),
        ["HyperlinkButtonBackgroundPointerOver"] = Color.FromArgb(0x1B, 0xF5, 0xE7, 0xD4),
        ["HyperlinkButtonBackgroundPressed"] = Color.FromArgb(0x28, 0xF5, 0xE7, 0xD4),
        ["CardBackgroundFillColorDefaultBrush"] = Color.FromArgb(0xFF, 0x2F, 0x29, 0x24),
        ["LayerFillColorDefaultBrush"] = Color.FromArgb(0xFF, 0x1D, 0x18, 0x15),
        ["SubtleFillColorSecondaryBrush"] = Color.FromArgb(0x1B, 0xF5, 0xE7, 0xD4),
        ["SubtleFillColorTertiaryBrush"] = Color.FromArgb(0x28, 0xF5, 0xE7, 0xD4),
        ["ControlFillColorDefaultBrush"] = Color.FromArgb(0xFF, 0x2F, 0x29, 0x24),
        ["ControlFillColorSecondaryBrush"] = Color.FromArgb(0xFF, 0x38, 0x31, 0x2B),
        ["ControlAltFillColorSecondaryBrush"] = Color.FromArgb(0xFF, 0x1B, 0x17, 0x14),
        ["CardStrokeColorDefaultBrush"] = Color.FromArgb(0x1A, 0xF5, 0xE7, 0xD4),
        ["SurfaceStrokeColorDefaultBrush"] = Color.FromArgb(0x22, 0xF5, 0xE7, 0xD4),
        ["DividerStrokeColorDefaultBrush"] = Color.FromArgb(0x17, 0xF5, 0xE7, 0xD4),
        ["SmokeFillColorDefaultBrush"] = Color.FromArgb(0x78, 0x0A, 0x08, 0x07),
        ["SystemFillColorCriticalBrush"] = Color.FromArgb(0xFF, 0xE9, 0x71, 0x6C),
        ["SystemFillColorCautionBrush"] = Color.FromArgb(0xFF, 0xC5, 0x8A, 0x35),
        ["SystemFillColorSuccessBrush"] = Color.FromArgb(0xFF, 0x58, 0xA5, 0x6F),
        ["AccentFillColorDefaultBrush"] = Color.FromArgb(0xFF, 0xDB, 0x71, 0x77),
        ["AccentFillColorSecondaryBrush"] = Color.FromArgb(0xFF, 0xE3, 0x84, 0x8A),
        ["AccentFillColorTertiaryBrush"] = Color.FromArgb(0xFF, 0xC9, 0x62, 0x68),
        ["AccentFillColorSelectedTextBackgroundBrush"] = Color.FromArgb(0xFF, 0xDB, 0x71, 0x77),
        ["TextOnAccentFillColorPrimaryBrush"] = Color.FromArgb(0xFF, 0x1A, 0x14, 0x12),
        ["TreeViewItemBackground"] = Colors.Transparent,
        ["SkaldaPageBackground"] = Color.FromArgb(0xFF, 0x25, 0x20, 0x1C),
        ["SkaldaSettingsContentBackground"] = Color.FromArgb(0xFF, 0x2F, 0x29, 0x24),
        ["SkaldaSheetRimBrush"] = Color.FromArgb(0x0F, 0xF5, 0xE7, 0xD4),
        ["SkaldaPlateFill"] = Color.FromArgb(0x14, 0xF5, 0xE7, 0xD4),
        ["SkaldaPlateFillHover"] = Color.FromArgb(0x22, 0xF5, 0xE7, 0xD4),
        ["SkaldaPlateStroke"] = Color.FromArgb(0x1A, 0xF5, 0xE7, 0xD4),
        ["SkaldaShellPlateBackground"] = Color.FromArgb(0xD6, 0x2A, 0x24, 0x1F),
        ["SkaldaBlockHoverBrush"] = Color.FromArgb(0x0F, 0xF5, 0xE7, 0xD4),
    };

    private static string _activeAccentId = ConceptATokens.DefaultAccent.Id;
    private static Rgb _activeAccentLightFill = ConceptATokens.DefaultAccent.LightFill;
    private static Rgb _activeAccentDarkFill = ConceptATokens.DefaultAccent.DarkFill;

    public static string ActiveAccentId => _activeAccentId;
    public static Rgb ActiveAccentFill(bool dark) => dark ? _activeAccentDarkFill : _activeAccentLightFill;

    /// <summary>
    /// Applies one of the 8 Concept A OKLCH accents or an adapted <c>custom:#RRGGBB</c> accent live across
    /// both Light and Dark theme dictionaries (updating existing <see cref="SolidColorBrush"/> instances in-place).
    /// </summary>
    public static void ApplyAccent(string? accentSetting)
    {
        var normalized = ConceptATokens.NormalizeAccentId(accentSetting);
        _activeAccentId = normalized;
        var light = ConceptATokens.ResolveAccentStops(normalized, dark: false);
        var dark = ConceptATokens.ResolveAccentStops(normalized, dark: true);
        _activeAccentLightFill = light.Fill;
        _activeAccentDarkFill = dark.Fill;

        UpdateAccentDictionary(LightColors, light);
        UpdateAccentDictionary(DarkColors, dark);

        if (Application.Current?.Resources is not { } root) return;
        ApplyAccentToResourceDictionary(root, dark: false, light);
        ApplyAccentToResourceDictionary(root, dark: true, dark);

        // Update WinUI SystemAccentColor* tokens strictly per mode:
        // WinUI Light ThemeDictionary reads Dark1..3, while Dark ThemeDictionary reads Light1..3.
        var active = IsDark ? dark : light;
        root["SystemAccentColor"] = ToColor(active.Fill);
        root["SystemAccentColorDark1"] = ToColor(light.Fill);
        root["SystemAccentColorDark2"] = ToColor(light.Hover);
        root["SystemAccentColorDark3"] = ToColor(light.Pressed);
        root["SystemAccentColorLight1"] = ToColor(dark.Hover);
        root["SystemAccentColorLight2"] = ToColor(dark.Fill);
        root["SystemAccentColorLight3"] = ToColor(dark.Pressed);
    }

    private static void UpdateAccentDictionary(
        Dictionary<string, Color> dict,
        (Rgb Fill, Rgb Hover, Rgb Pressed, Rgb OnAccent, Rgb TextOnSheet) stops)
    {
        dict["AccentFillColorDefaultBrush"] = ToColor(stops.Fill);
        dict["AccentFillColorSecondaryBrush"] = ToColor(stops.Hover);
        dict["AccentFillColorTertiaryBrush"] = ToColor(stops.Pressed);
        dict["AccentFillColorSelectedTextBackgroundBrush"] = ToColor(stops.Fill);
        dict["AccentButtonBackground"] = ToColor(stops.Fill);
        dict["AccentButtonBackgroundPointerOver"] = ToColor(stops.Hover);
        dict["AccentButtonBackgroundPressed"] = ToColor(stops.Pressed);
        dict["AccentButtonForeground"] = ToColor(stops.OnAccent);
        dict["AccentButtonForegroundPointerOver"] = ToColor(stops.OnAccent);
        dict["AccentButtonForegroundPressed"] = ToColor(stops.OnAccent);
        dict["AccentTextFillColorPrimaryBrush"] = ToColor(stops.TextOnSheet);
        dict["TextOnAccentFillColorPrimaryBrush"] = ToColor(stops.OnAccent);
    }

    private static void ApplyAccentToResourceDictionary(
        ResourceDictionary root,
        bool dark,
        (Rgb Fill, Rgb Hover, Rgb Pressed, Rgb OnAccent, Rgb TextOnSheet) stops)
    {
        var themeKey = dark ? "Dark" : "Light";
        if (!root.ThemeDictionaries.TryGetValue(themeKey, out var obj) || obj is not ResourceDictionary td)
            return;

        ApplyAccentStopsToDictionary(td, dark, stops);
    }

    internal static void ApplyAccentStopsToDictionary(
        ResourceDictionary td,
        bool dark,
        (Rgb Fill, Rgb Hover, Rgb Pressed, Rgb OnAccent, Rgb TextOnSheet) stops)
    {
        var fill = ToColor(stops.Fill);
        var hover = ToColor(stops.Hover);
        var pressed = ToColor(stops.Pressed);
        var disabled = Color.FromArgb(0x55, stops.Fill.R, stops.Fill.G, stops.Fill.B);
        var onAccent = ToColor(stops.OnAccent);
        var textPrimary = ToColor(stops.TextOnSheet);
        var textHover = ToColor(dark
            ? ColorSpace.Mix(stops.TextOnSheet, new Rgb(255, 255, 255), 0.12)
            : ColorSpace.Mix(stops.TextOnSheet, new Rgb(0, 0, 0), 0.14));
        var textPressed = ToColor(dark
            ? ColorSpace.Mix(stops.TextOnSheet, new Rgb(0, 0, 0), 0.12)
            : ColorSpace.Mix(stops.TextOnSheet, new Rgb(0, 0, 0), 0.26));

        static void SetColor(ResourceDictionary d, string key, Color color)
        {
            if (d.TryGetValue(key, out var existing) && existing is SolidColorBrush scb)
                scb.Color = color;
            else
                d[key] = new SolidColorBrush(color);
        }

        foreach (var k in new[]
        {
            "AccentFillColorDefaultBrush", "AccentFillColorSelectedTextBackgroundBrush",
            "AccentButtonBackground", "AccentButtonBorderBrush",
            "ToggleSwitchFillOn", "ToggleSwitchStrokeOn",
            "CheckBoxCheckBackgroundFillChecked", "CheckBoxCheckBackgroundStrokeChecked",
            "SliderTrackValueFill", "SliderThumbBackground", "ListViewItemSelectionIndicatorBrush",
            "TreeViewItemSelectionIndicatorBrush", "RadioButtonOuterEllipseCheckedFill",
            "RadioButtonOuterEllipseCheckedStroke", "TextControlBorderBrushFocused",
            "TextControlSelectionHighlightColor", "RichEditBoxSelectionHighlightColor",
            "SystemControlFocusVisualPrimaryBrush", "InfoBarInformationalSeverityIconBackground",
        }) SetColor(td, k, fill);

        SetColor(td, "AccentButtonBackgroundDisabled", disabled);

        foreach (var k in new[]
        {
            "AccentFillColorSecondaryBrush", "AccentButtonBackgroundPointerOver", "AccentButtonBorderBrushPointerOver",
            "ToggleSwitchFillOnPointerOver", "ToggleSwitchStrokeOnPointerOver",
            "CheckBoxCheckBackgroundFillCheckedPointerOver", "CheckBoxCheckBackgroundStrokeCheckedPointerOver",
            "SliderTrackValueFillPointerOver", "SliderThumbBackgroundPointerOver",
            "ListViewItemSelectionIndicatorPointerOverBrush",
            "RadioButtonOuterEllipseCheckedFillPointerOver", "RadioButtonOuterEllipseCheckedStrokePointerOver",
        }) SetColor(td, k, hover);

        foreach (var k in new[]
        {
            "AccentFillColorTertiaryBrush", "AccentButtonBackgroundPressed", "AccentButtonBorderBrushPressed",
            "ToggleSwitchFillOnPressed", "ToggleSwitchStrokeOnPressed",
            "CheckBoxCheckBackgroundFillCheckedPressed", "CheckBoxCheckBackgroundStrokeCheckedPressed",
            "SliderTrackValueFillPressed", "SliderThumbBackgroundPressed",
            "ListViewItemSelectionIndicatorPressedBrush",
            "RadioButtonOuterEllipseCheckedFillPressed", "RadioButtonOuterEllipseCheckedStrokePressed",
        }) SetColor(td, k, pressed);

        foreach (var k in new[]
        {
            "TextOnAccentFillColorPrimaryBrush",
            "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed",
            "ToggleSwitchKnobFillOn", "ToggleSwitchKnobFillOnPointerOver", "ToggleSwitchKnobFillOnPressed",
            "CheckBoxCheckGlyphForegroundChecked", "CheckBoxCheckGlyphForegroundCheckedPointerOver", "CheckBoxCheckGlyphForegroundCheckedPressed",
            "RadioButtonCheckGlyphFill",
        }) SetColor(td, k, onAccent);

        SetColor(td, "AccentTextFillColorPrimaryBrush", textPrimary);
        SetColor(td, "AccentTextFillColorSecondaryBrush", textHover);
        SetColor(td, "AccentTextFillColorTertiaryBrush", textPrimary);
        SetColor(td, "HyperlinkForeground", textPrimary);
        SetColor(td, "HyperlinkForegroundPointerOver", textHover);
        SetColor(td, "HyperlinkForegroundPressed", textPressed);
    }

    /// <summary>
    /// Applies unified Concept A surface + active accent tokens to any <see cref="ContentDialog"/> so Primary buttons
    /// follow the active Concept A accent and Close/Secondary buttons always stay neutral surface buttons.
    /// </summary>
    public static void ApplyDialogConceptA(ContentDialog dialog, bool dark)
    {
        var theme = dark ? ElementTheme.Dark : ElementTheme.Light;
        var ladder = ConceptATokens.ForTheme(dark);
        var stops = ConceptATokens.ResolveAccentStops(_activeAccentId, dark);
        dialog.RequestedTheme = theme;
        dialog.CornerRadius = new CornerRadius(CoverGeometry.ShellCornerRadius);
        dialog.Background = ToBrush(ladder.Sheet);
        dialog.BorderBrush = ToBrush(ladder.BorderBase, ladder.BorderAlphaMatte);
        dialog.Foreground = ToBrush(ladder.InkPrimary);
        dialog.Resources["ContentDialogBackground"] = ToBrush(ladder.Sheet);
        dialog.Resources["ContentDialogTopOverlay"] = ToBrush(ladder.Sheet);
        dialog.Resources["ContentDialogBorderBrush"] = ToBrush(ladder.BorderBase, ladder.BorderAlphaMatte);

        var lightStops = ConceptATokens.ResolveAccentStops(_activeAccentId, dark: false);
        var darkStops = ConceptATokens.ResolveAccentStops(_activeAccentId, dark: true);
        ApplyAccentStopsToDictionary(dialog.Resources, dark, stops);
        ApplyAccentStopsToDictionary(EnsureThemeDict(dialog, "Light"), false, lightStops);
        ApplyAccentStopsToDictionary(EnsureThemeDict(dialog, "Dark"), true, darkStops);

        // Neutral surface colors for Close / Secondary buttons inside ContentDialog
        var btnBg = ToBrush(ladder.ElevatedCard);
        var btnHover = ToBrush(ColorSpace.Mix(ladder.ElevatedCard, ladder.InkPrimary, 0.06));
        var btnPress = ToBrush(ColorSpace.Mix(ladder.ElevatedCard, ladder.InkPrimary, 0.11));
        var btnBorder = ToBrush(ladder.BorderBase, ladder.BorderAlphaMatte);
        var btnFg = ToBrush(ladder.InkPrimary);
        dialog.Resources["ButtonBackground"] = btnBg;
        dialog.Resources["ButtonBackgroundPointerOver"] = btnHover;
        dialog.Resources["ButtonBackgroundPressed"] = btnPress;
        dialog.Resources["ButtonBorderBrush"] = btnBorder;
        dialog.Resources["ButtonBorderBrushPointerOver"] = btnBorder;
        dialog.Resources["ButtonBorderBrushPressed"] = btnBorder;
        dialog.Resources["ButtonForeground"] = btnFg;
        dialog.Resources["ButtonForegroundPointerOver"] = btnFg;
        dialog.Resources["ButtonForegroundPressed"] = ToBrush(ladder.InkSecondary);
    }

    /// <summary>
    /// Refreshes ALL live accent-colored controls in a visual subtree immediately when switching Theme or Accent:
    /// AccentButtonStyle &amp; Toolbar.Accent buttons, ToggleSwitches, CheckBoxes, Sliders, RadioButtons, TextBox/RichEditBox
    /// selection highlight, and ListView selection indicators.
    /// </summary>
    public static void RefreshAccentInSubtree(DependencyObject root, bool dark)
    {
        var stops = ConceptATokens.ResolveAccentStops(_activeAccentId, dark);
        var lightStops = ConceptATokens.ResolveAccentStops(_activeAccentId, dark: false);
        var darkStops = ConceptATokens.ResolveAccentStops(_activeAccentId, dark: true);
        var fillBrush = ToBrush(stops.Fill);
        var hoverBrush = ToBrush(stops.Hover);
        var pressedBrush = ToBrush(stops.Pressed);
        var onAccentBrush = ToBrush(stops.OnAccent);
        var accentStyle = Application.Current?.Resources.TryGetValue("AccentButtonStyle", out var st) == true ? st as Style : null;
        var theme = dark ? ElementTheme.Dark : ElementTheme.Light;
        var opposite = dark ? ElementTheme.Light : ElementTheme.Dark;

        static void BounceThemeIfLoaded(FrameworkElement fe, ElementTheme opp, ElementTheme target)
        {
            if (!fe.IsLoaded) { fe.RequestedTheme = target; return; }
            fe.RequestedTheme = opp;
            fe.RequestedTheme = target;
        }

        void Walk(DependencyObject node)
        {
            switch (node)
            {
                case Button b when Toolbar.GetKind(b) == "Accent" || (accentStyle is not null && ReferenceEquals(b.Style, accentStyle)):
                    Toolbar.ApplyAccentContrast(b);
                    break;
                case ToggleSwitch ts:
                    ApplyAccentStopsToDictionary(ts.Resources, dark, stops);
                    ApplyAccentStopsToDictionary(EnsureThemeDict(ts, "Light"), false, lightStops);
                    ApplyAccentStopsToDictionary(EnsureThemeDict(ts, "Dark"), true, darkStops);
                    ts.Foreground = Brush("TextFillColorPrimaryBrush", dark);
                    BounceThemeIfLoaded(ts, opposite, theme);
                    break;
                case CheckBox cb when cb.Name != "TodoBox":
                    ApplyAccentStopsToDictionary(cb.Resources, dark, stops);
                    ApplyAccentStopsToDictionary(EnsureThemeDict(cb, "Light"), false, lightStops);
                    ApplyAccentStopsToDictionary(EnsureThemeDict(cb, "Dark"), true, darkStops);
                    cb.Foreground = Brush("TextFillColorPrimaryBrush", dark);
                    BounceThemeIfLoaded(cb, opposite, theme);
                    break;
                case RadioButton rb:
                    ApplyAccentStopsToDictionary(rb.Resources, dark, stops);
                    ApplyAccentStopsToDictionary(EnsureThemeDict(rb, "Light"), false, lightStops);
                    ApplyAccentStopsToDictionary(EnsureThemeDict(rb, "Dark"), true, darkStops);
                    rb.Foreground = Brush("TextFillColorPrimaryBrush", dark);
                    BounceThemeIfLoaded(rb, opposite, theme);
                    break;
                case Slider sl:
                    ApplyAccentStopsToDictionary(sl.Resources, dark, stops);
                    ApplyAccentStopsToDictionary(EnsureThemeDict(sl, "Light"), false, lightStops);
                    ApplyAccentStopsToDictionary(EnsureThemeDict(sl, "Dark"), true, darkStops);
                    BounceThemeIfLoaded(sl, opposite, theme);
                    break;
                case TextBox tb:
                    tb.SelectionHighlightColor = CloneBrush(fillBrush) as SolidColorBrush;
                    tb.Resources["TextControlBorderBrushFocused"] = CloneBrush(fillBrush);
                    break;
                case RichEditBox reb:
                    reb.SelectionHighlightColor = CloneBrush(fillBrush) as SolidColorBrush;
                    reb.Resources["TextControlBorderBrushFocused"] = CloneBrush(fillBrush);
                    break;
                case ListView lv:
                    lv.Resources["ListViewItemSelectionIndicatorBrush"] = CloneBrush(fillBrush);
                    lv.Resources["ListViewItemSelectionIndicatorPointerOverBrush"] = CloneBrush(hoverBrush);
                    lv.Resources["ListViewItemSelectionIndicatorPressedBrush"] = CloneBrush(pressedBrush);
                    foreach (var item in lv.Items)
                    {
                        if (lv.ContainerFromItem(item) is ListViewItem lvi)
                        {
                            lvi.Resources["ListViewItemSelectionIndicatorBrush"] = CloneBrush(fillBrush);
                            lvi.Resources["ListViewItemSelectionIndicatorPointerOverBrush"] = CloneBrush(hoverBrush);
                            lvi.Resources["ListViewItemSelectionIndicatorPressedBrush"] = CloneBrush(pressedBrush);
                            BounceThemeIfLoaded(lvi, opposite, theme);
                        }
                    }
                    break;
                case ProgressBar pb:
                    pb.Foreground = CloneBrush(fillBrush);
                    break;
                case Border bd when bd.Name is "ProfileBadge" or "AnimationPreviewPill":
                    bd.Background = CloneBrush(fillBrush);
                    break;
            }

            // Also update OnAccent foreground inside ProfileBadge
            if (node is Border { Name: "ProfileBadge" } badge)
            {
                PropagateIconForeground(badge, onAccentBrush);
            }

            var count = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++)
                Walk(VisualTreeHelper.GetChild(node, i));
        }

        Walk(root);
    }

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
        var restBrush = ToBrush(useSecondaryRest ? palette.SecondaryText : palette.Icon);
        c.Foreground = restBrush;
        PropagateIconForeground(c, restBrush);
    }

    /// <summary>
    /// Directly refreshes realized <see cref="PathIcon"/> and <see cref="ContentPresenter"/> foregrounds inside a button
    /// so WinUI 3 never retains stale cached VisualState foregrounds on unhovered or previously hidden controls.
    /// </summary>
    internal static void PropagateIconForeground(DependencyObject root, Brush brush)
    {
        if (root is ContentControl cc && cc.Content is DependencyObject contentObj)
            PropagateIconForegroundInner(contentObj, brush);
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Border { Name: "CommentCountBadge" }) continue;
            if (child is ContentPresenter cp)
                cp.Foreground = CloneBrush(brush);
            else if (child is PathIcon pi)
                pi.Foreground = CloneBrush(brush);
            PropagateIconForeground(child, brush);
        }
    }

    private static void PropagateIconForegroundInner(DependencyObject node, Brush brush)
    {
        if (node is Border { Name: "CommentCountBadge" }) return;
        if (node is PathIcon pi)
        {
            pi.Foreground = CloneBrush(brush);
            return;
        }
        if (node is Panel panel)
        {
            foreach (var child in panel.Children)
                PropagateIconForegroundInner(child, brush);
        }
        else if (node is Border { Child: DependencyObject child })
        {
            PropagateIconForegroundInner(child, brush);
        }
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
