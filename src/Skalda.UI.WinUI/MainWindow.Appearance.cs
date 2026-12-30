using Skalda.Core.Localization;
using Skalda.Core.Theming;
using Skalda.UI.WinUI.Services;
using Skalda.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Skalda.UI.WinUI;

/// <summary>Unified Concept A window material (Mica / Mica Alt / Acrylic / Solid), tonal shell plates, and live accent propagation.</summary>
public sealed partial class MainWindow
{
    private SkaldaBackdrop? _backdrop;
    private bool _applyingAppearance;
    private bool _effectiveSolidSurface;
    private AdaptiveControlPalette? _railPlatePalette, _topRightPalette, _sidebarPalette;
    private Color? _railPlateColor, _railPlateBorderColor, _topRightPlateColor, _topRightPlateBorderColor;

    private static Color ToColor(Rgb c) => Color.FromArgb(255, c.R, c.G, c.B);

    /// <summary>Concept A solid window backdrop (#14110F Dark / #E9E2D7 Light), distinctly separated from ContentSheet (#25201C / #FAF7F1).</summary>
    private static Color SolidBase(bool dark) => ToColor(ConceptATokens.ForTheme(dark).WindowBackdrop);

    /// <summary>Applies every Concept A appearance preference at once (theme, accent, backdrop, surfaces, overlays, tabs, blocks).</summary>
    internal void ApplyAppearance()
    {
        if (_applyingAppearance) return;
        _applyingAppearance = true;
        try
        {
            var ap = ViewModel.Appearance;
            var dark = IsResolvedDark;
            Helpers.PageSurface.SetTheme(dark);
            Helpers.ThemeResolver.ApplyAccent(ap.AccentTheme);
            ViewModel.Settings.ReportEffectiveTheme(dark);
            ApplyBackdrop(ap, dark);
            ApplyConceptAPlates(ap, dark);
            ApplyPopupMaterial(ap, dark);
            SidebarRoot.Background = ViewModel.Metrics.SidebarOverlay && ViewModel.IsSidebarOpen
                ? FloatingSidebarBrush(ap, dark)
                : SidebarBrush();
            ApplyChromeContrast(ap, dark);
            RefreshAllTabColours();
            RefreshTreePlates();
            RefreshRealizedPageViews();
            SyncIncomingInviteBanner();
            SyncErrorBarTheme();
            SettingsOverlay.RefreshTheme(dark);
            Helpers.ThemeResolver.RefreshAccentInSubtree(RootGrid, dark);
        }
        finally { _applyingAppearance = false; }
    }

    // ------------------------------------------------------------------ system backdrop

    private void ApplyBackdrop(AppearanceSettings ap, bool dark)
    {
        // "Turn off transparency completely": no system backdrop at all, the window is a solid Concept A colour
        var requested = ap.DisableTransparency ? BackdropKinds.Solid : BackdropKinds.Normalize(ap.Backdrop);
        var supported = SkaldaBackdrop.IsSupported(requested);
        var effective = supported ? requested : BackdropKinds.Solid;
        ViewModel.Settings.ReportBackdropFallback(supported ? null : L.T("thm.unsupported", L.T(requested switch
        {
            BackdropKinds.MicaAlt => "thm.micaAlt",
            BackdropKinds.Acrylic => "thm.acrylic",
            _ => "thm.mica",
        })));

        if (effective == BackdropKinds.Solid)
        {
            _effectiveSolidSurface = true;
            if (SystemBackdrop is not null) SystemBackdrop = null;
            _backdrop = null;
            RootGrid.Background = new SolidColorBrush(SolidBase(dark));
            return;
        }

        _effectiveSolidSurface = false;
        RootGrid.Background = null;
        if (_backdrop is null || _backdrop.Kind != effective || SystemBackdrop is null)
        {
            _backdrop = new SkaldaBackdrop(effective);
            SystemBackdrop = _backdrop;
        }
        // Concept A warm stationery Mica/Acrylic tint (never overridden by retired legacy gradients)
        var tint = dark ? Color.FromArgb(255, 0x18, 0x13, 0x10) : Color.FromArgb(255, 0xE9, 0xE2, 0xD7);
        var effectiveTint = effective == BackdropKinds.Acrylic
            ? Math.Clamp(ap.TintOpacity * 0.72, 0.14, 0.78)
            : Math.Max(ap.TintOpacity, dark ? 0.78 : 0.86);
        var effectiveLuminosity = effective == BackdropKinds.Acrylic
            ? Math.Clamp(ap.LuminosityOpacity * 0.82, 0.24, 0.92)
            : Math.Max(ap.LuminosityOpacity, dark ? 0.88 : 0.95);
        _backdrop.Update(effectiveTint, effectiveLuminosity, tint, SolidBase(dark), dark);
    }

    // ------------------------------------------------------------------ Concept A plates (single source of truth)

    private void ApplyConceptAPlates(AppearanceSettings ap, bool dark)
    {
        ThemeLayer.Visibility = Visibility.Collapsed;
        ContentVeil.Visibility = Visibility.Collapsed;
        _sidebarPalette = null;

        var baseRgb = new Rgb(SolidBase(dark).R, SolidBase(dark).G, SolidBase(dark).B);
        var ladder = ConceptATokens.ForTheme(dark);
        var isMatte = ap.DisableTransparency || _effectiveSolidSurface;
        var plateRgb = isMatte ? ladder.RailPlateMatte : ladder.RailPlateGlass;
        var plateAlpha = isMatte ? (byte)255 : ladder.RailPlateGlassAlpha;
        var rimAlpha = isMatte ? ladder.BorderAlphaMatte : ladder.BorderAlphaGlass;
        var effectivePlate = AdaptiveContrastEngine.ComputeEffectiveBackground(baseRgb, (plateRgb, plateAlpha / 255.0));
        var defaultPalette = Wcag.ComputeAdaptivePalette(effectivePlate) with
        {
            PrimaryText = ladder.InkPrimary,
            SecondaryText = ladder.InkSecondary,
            Icon = ladder.InkPrimary,
            HoverFill = ladder.HoverOverlay,
            HoverFillAlpha = ladder.HoverAlpha / 255.0,
            PressedFill = ladder.HoverOverlay,
            PressedFillAlpha = ladder.PressedAlpha / 255.0,
        };
        var defaultColor = Color.FromArgb(plateAlpha, plateRgb.R, plateRgb.G, plateRgb.B);
        var defaultBorderColor = Color.FromArgb(rimAlpha, ladder.BorderBase.R, ladder.BorderBase.G, ladder.BorderBase.B);
        _railPlateColor = _topRightPlateColor = defaultColor;
        _railPlateBorderColor = _topRightPlateBorderColor = defaultBorderColor;
        _railPlatePalette = _topRightPalette = defaultPalette;
    }

    /// <summary>Updates tonal shell plate fills + 1 DIP tonal rims and adapts all rail, top-bar, and tree foregrounds for WCAG AA contrast.</summary>
    private void ApplyChromeContrast(AppearanceSettings ap, bool dark)
    {
        LeftActivityRail.Background = Helpers.SurfaceDepth.Plate(_railPlateColor is { } rc ? new SolidColorBrush(rc) : Helpers.ThemeResolver.Brush("SkaldaShellPlateBackground", dark));
        LeftActivityRail.BorderBrush = _railPlateBorderColor is { } rbc ? new SolidColorBrush(rbc) : Helpers.ThemeResolver.Brush("SkaldaPlateStroke", dark);
        LeftActivityRail.BorderThickness = new Thickness(1);
        TitleRightPlate.Background = Helpers.SurfaceDepth.Plate(_topRightPlateColor is { } trc ? new SolidColorBrush(trc) : Helpers.ThemeResolver.Brush("SkaldaShellPlateBackground", dark));
        TitleRightPlate.BorderBrush = _topRightPlateBorderColor is { } trbc ? new SolidColorBrush(trbc) : Helpers.ThemeResolver.Brush("SkaldaPlateStroke", dark);
        TitleRightPlate.BorderThickness = new Thickness(1);
        WorkspaceHeaderBar.Background = TitleRightPlate.Background;
        WorkspaceHeaderBar.BorderBrush = TitleRightPlate.BorderBrush;

        var railControls = RailButtons();
        if (_railPlatePalette is { } rpp)
        {
            foreach (var b in railControls) Helpers.Toolbar.SetCustomSurface(b, rpp);
        }
        else
        {
            foreach (var b in railControls) Helpers.Toolbar.ClearCustomSurface(b, dark);
        }

        Helpers.Toolbar.ClearCustomSurface(AddTabButton, dark);

        var rightControls = new Microsoft.UI.Xaml.Controls.Button[]
            { UndoButton, RedoButton, WindowMinimizeButton, WindowMaximizeButton, WindowCloseButton };
        if (_topRightPalette is { } rp)
        {
            foreach (var b in rightControls) Helpers.Toolbar.SetCustomSurface(b, rp);
        }
        else
        {
            foreach (var b in rightControls) Helpers.Toolbar.ClearCustomSurface(b, dark);
        }
        ConfigureCloseButtonPalette();

        var sidebarTreeControls = new Microsoft.UI.Xaml.Controls.Button[] { VaultSwitcher, NewMenuButton, NewPageButton };
        foreach (var b in sidebarTreeControls) Helpers.Toolbar.ClearCustomSurface(b, dark);
        var secBrush = Helpers.ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);
        var priBrush = Helpers.ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
        FavoritesHeader.Foreground = secBrush;
        WorkspaceHeader.Foreground = priBrush;
        RemoteSectionsHeader.Foreground = secBrush;
        PagesTree.Foreground = priBrush;
        FavoritesList.Foreground = priBrush;
        ProfileAvatarText.Foreground = _railPlatePalette is { } fpp ? Helpers.ThemeResolver.ToBrush(fpp.PrimaryText) : priBrush;
        RefreshRemoteSectionsContrast(null, dark);
    }

    private void RefreshRemoteSectionsContrast(AdaptiveControlPalette? sidebarPalette, bool dark)
    {
        var pri = sidebarPalette is not null
            ? Helpers.ThemeResolver.ToBrush(sidebarPalette.PrimaryText)
            : Helpers.ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
        var sec = sidebarPalette is not null
            ? Helpers.ThemeResolver.ToBrush(sidebarPalette.SecondaryText)
            : Helpers.ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);
        foreach (var d in Descendants(RemoteSectionsPanel))
        {
            if (d is Microsoft.UI.Xaml.Controls.Button b && Helpers.Toolbar.GetKind(b) is not null)
            {
                if (sidebarPalette is not null) Helpers.Toolbar.SetCustomSurface(b, sidebarPalette);
                else Helpers.Toolbar.ClearCustomSurface(b, dark);
                foreach (var tb in Descendants(b).OfType<Microsoft.UI.Xaml.Controls.TextBlock>())
                    tb.Foreground = pri;
            }
            else if (d is Microsoft.UI.Xaml.Controls.TextBlock tb && !ReferenceEquals(tb, RemoteSectionsHeader) && tb.FontSize <= 11.5)
            {
                tb.Foreground = sec;
            }
        }
    }

    // ------------------------------------------------------------------ sidebar and popups

    internal Brush FloatingSidebarBrush(AppearanceSettings ap, bool dark) =>
        new SolidColorBrush(SolidBase(dark));

    /// <summary>Translucent: the window material shows through. Otherwise a solid Concept A surface.</summary>
    private Brush? SidebarBrush()
    {
        var ap = ViewModel.Appearance;
        var dark = IsResolvedDark;
        var c = SolidBase(dark);
        if (ap.DisableTransparency || _effectiveSolidSurface) return new SolidColorBrush(c);
        if (ap.TranslucentSidebar) return null;
        return new SolidColorBrush(c);
    }

    private static Brush PopupBrush(bool translucent, bool dark)
    {
        var ladder = ConceptATokens.ForTheme(dark);
        var cardColor = ToColor(ladder.ElevatedCard);
        return translucent
            ? new AcrylicBrush
            {
                TintColor = dark ? Color.FromArgb(255, 0x2A, 0x24, 0x1F) : Color.FromArgb(255, 0xF3, 0xED, 0xE3),
                TintOpacity = 0.83, TintLuminosityOpacity = 0.94, FallbackColor = cardColor,
            }
            : new SolidColorBrush(cardColor);
    }

    private void ApplyPopupMaterial(AppearanceSettings ap, bool dark)
    {
        var translucent = ap.TranslucentPopups && !ap.DisableTransparency && !_effectiveSolidSurface;
        var popup = PopupBrush(translucent, dark);
        SearchPanelBorder.Background = popup;
        TrashPanelBorder.Background = popup;
        SettingsOverlay.SetNavBackground(popup, isDarkOverride: dark);
        try
        {
            // Menus and flyouts follow their own theme: each theme dictionary gets the brush made for it, so a menu is never a
            // light surface with the dark theme's white text (or the other way round).
            foreach (var (key, isDark) in new[] { ("Light", false), ("Dark", true) })
            {
                if (Application.Current.Resources.ThemeDictionaries.TryGetValue(key, out var d) && d is ResourceDictionary dict)
                {
                    dict["FlyoutPresenterBackground"] = PopupBrush(translucent, isDark);
                    dict["MenuFlyoutPresenterBackground"] = PopupBrush(translucent, isDark);
                    dict["SkaldaPopupBackground"] = PopupBrush(translucent, isDark);
                    dict["FlyoutPresenterForeground"] = Helpers.ThemeResolver.Brush("TextFillColorPrimaryBrush", isDark);
                    dict["MenuFlyoutPresenterForeground"] = Helpers.ThemeResolver.Brush("TextFillColorPrimaryBrush", isDark);
                }
            }
        }
        catch (Exception ex) { Skalda.Core.Diagnostics.Log.Warning("Could not override the menu background", ex); }
    }
}
