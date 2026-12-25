using System.Runtime.InteropServices.WindowsRuntime;
using Skalda.Core.Localization;
using Skalda.Core.Theming;
using Skalda.UI.WinUI.Services;
using Skalda.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;

namespace Skalda.UI.WinUI;

/// <summary>Window material (Mica / Mica Alt / Acrylic / Solid), the gradient theme with its grain, and translucent panels.</summary>
public sealed partial class MainWindow
{
    private SkaldaBackdrop? _backdrop;
    private Brush? _gradientBrush;
    private WriteableBitmap? _grain;
    private bool _applyingAppearance;
    private bool _effectiveSolidSurface;
    private AdaptiveControlPalette? _railPlatePalette, _topCenterPalette, _topRightPalette, _sidebarPalette, _navPalette;
    private Color? _railPlateColor, _railPlateBorderColor, _topRightPlateColor, _topRightPlateBorderColor;

    private static Color ToColor(Rgb c) => Color.FromArgb(255, c.R, c.G, c.B);

    /// <summary>Concept A solid window backdrop (#14110F Dark / #E9E2D7 Light), distinctly separated from ContentSheet (#25201C / #FAF7F1).</summary>
    private static Color SolidBase(bool dark) => ToColor(ConceptATokens.ForTheme(dark).WindowBackdrop);

    /// <summary>Applies every appearance preference at once. Cheap enough to run on each slider tick (live preview).</summary>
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
            ApplyGradient(ap, dark);
            ApplyPopupMaterial(ap, dark);
            SidebarRoot.Background = ViewModel.Metrics.SidebarOverlay && ViewModel.IsSidebarOpen
                ? FloatingSidebarBrush(ap, dark)
                : SidebarBrush();
            ApplyChromeContrast(ap, dark);
            RefreshAllTabColours();
            RefreshTreePlates();
            RefreshRealizedPageViews();
        }
        finally { _applyingAppearance = false; }
    }

    // ------------------------------------------------------------------ system backdrop

    private void ApplyBackdrop(AppearanceSettings ap, bool dark)
    {
        // "Turn off transparency completely": no system backdrop at all, the window is a solid colour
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
        // Concept A warm stationery Mica/Acrylic tint (stays warmly balanced even over vivid desktop wallpapers)
        var tint = dark ? Color.FromArgb(255, 0x18, 0x13, 0x10) : Color.FromArgb(255, 0xE9, 0xE2, 0xD7);
        if (ap.Gradient.Enabled && ap.Gradient.Zone == GradientZone.Workspace)
            tint = ToColor(GradientEngine.Generate(ap.Gradient, dark).Surface);
        var effectiveTint = effective == BackdropKinds.Acrylic
            ? Math.Clamp(ap.TintOpacity * 0.72, 0.14, 0.78)
            : Math.Max(ap.TintOpacity, dark ? 0.78 : 0.86);
        var effectiveLuminosity = effective == BackdropKinds.Acrylic
            ? Math.Clamp(ap.LuminosityOpacity * 0.82, 0.24, 0.92)
            : Math.Max(ap.LuminosityOpacity, dark ? 0.88 : 0.95);
        _backdrop.Update(effectiveTint, effectiveLuminosity, tint, SolidBase(dark), dark);
    }

    // ------------------------------------------------------------------ gradient and grain

    private void ApplyGradient(AppearanceSettings ap, bool dark)
    {
        var spec = ap.Gradient;
        var baseRgb = new Rgb(SolidBase(dark).R, SolidBase(dark).G, SolidBase(dark).B);
        if (!spec.Enabled)
        {
            ThemeLayer.Visibility = Visibility.Collapsed;
            ContentVeil.Visibility = Visibility.Collapsed;
            _gradientBrush = null;
            _topCenterPalette = _sidebarPalette = _navPalette = null;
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
            return;
        }

        var palette = GradientEngine.Generate(spec, dark);
        var (x0, y0, x1, y1) = GradientEngine.Endpoints(palette.AngleDegrees);
        var material = BackdropKinds.Normalize(ap.Backdrop);
        var matte = ap.DisableTransparency || _effectiveSolidSurface;
        var stopAlpha = matte || material == BackdropKinds.Solid
            ? (byte)255
            : material == BackdropKinds.Acrylic ? (byte)185 : (byte)215;
        var brush = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(x0, y0), EndPoint = new Windows.Foundation.Point(x1, y1) };
        foreach (var (offset, color) in palette.Sample(9))
            brush.GradientStops.Add(new GradientStop { Offset = offset, Color = Color.FromArgb(stopAlpha, color.R, color.G, color.B) });
        GradientRect.Fill = brush;

        // Extend the active Zen color scheme across the entire top strip behind all tabs, +, Undo/Redo, and caption buttons.
        ThemeLayer.Opacity = 1.0;
        ThemeLayer.Visibility = Visibility.Visible;
        ContentVeil.Visibility = Visibility.Collapsed;
        _gradientBrush = brush;

        var totalW = Math.Max(640, RootGrid.ActualWidth);
        var totalH = Math.Max(480, RootGrid.ActualHeight);
        var yStrip = Math.Clamp(28.0 / totalH, 0.01, 0.12);
        var splitX = Math.Clamp((ViewModel.IsSidebarOpen && !ViewModel.Metrics.SidebarOverlay ? ViewModel.SidebarWidth : RailWidth) / totalW, 0.04, 0.30);

        var railSamples = SampleGradientSidebar(palette, x0, y0, x1, y1, Math.Clamp(32.0 / totalW, 0.01, 0.08));
        var topRightSamples = SampleGradientStrip(palette, x0, y0, x1, y1, 0.80, 0.99, yStrip);
        var treeSamples = SampleGradientSidebar(palette, x0, y0, x1, y1, splitX * 0.55);
        var sidebarTransparent = SidebarBrush() is null;
        var sidebarVeil = !sidebarTransparent && !ap.DisableTransparency ? 153.0 / 255.0 : 0.0;

        (_railPlateColor, _railPlateBorderColor, _railPlatePalette) = TonalPlateForRegion(railSamples, dark, matte, baseRgb, sidebarVeil);
        (_topRightPlateColor, _topRightPlateBorderColor, _topRightPalette) = TonalPlateForRegion(topRightSamples, dark, matte);
        _topCenterPalette = Wcag.ComputeAdaptivePalette(SampleGradientStrip(palette, x0, y0, x1, y1, splitX + 0.01, 0.80, yStrip));
        _navPalette = Wcag.ComputeAdaptivePalette(palette.Sample(5).Select(s => s.Color).ToList());
        _sidebarPalette = sidebarTransparent ? Wcag.ComputeAdaptivePalette(treeSamples) : null;

        if (spec.Grain > 0.0005)
        {
            EnsureGrain();
            GrainImage.Source = _grain;
            // Subtle high-frequency 1×1 px micro-grain capped strictly at 3% maximum visual opacity (zero coarse blotches)
            GrainImage.Stretch = Stretch.None;
            GrainImage.Opacity = Math.Clamp(spec.Grain / ThemeSpec.MaxGrain, 0, 1) * 0.03;
            GrainImage.Visibility = Visibility.Visible;
        }
        else GrainImage.Visibility = Visibility.Collapsed;
    }

    private static List<Rgb> SampleGradientStrip(ThemePalette palette, double x0, double y0, double x1, double y1, double fromX, double toX, double y)
    {
        var dx = x1 - x0;
        var dy = y1 - y0;
        var len2 = Math.Max(1e-6, dx * dx + dy * dy);
        var samples = new List<Rgb>(5);
        for (var i = 0; i < 5; i++)
        {
            var x = fromX + (toX - fromX) * (i / 4.0);
            var t = Math.Clamp(((x - x0) * dx + (y - y0) * dy) / len2, 0, 1);
            samples.Add(palette.ColorAt(t));
        }
        return samples;
    }

    private static List<Rgb> SampleGradientSidebar(ThemePalette palette, double x0, double y0, double x1, double y1, double x)
    {
        var dx = x1 - x0;
        var dy = y1 - y0;
        var len2 = Math.Max(1e-6, dx * dx + dy * dy);
        var samples = new List<Rgb>(5);
        for (var i = 0; i < 5; i++)
        {
            var y = 0.08 + 0.84 * (i / 4.0);
            var t = Math.Clamp(((x - x0) * dx + (y - y0) * dy) / len2, 0, 1);
            samples.Add(palette.ColorAt(t));
        }
        return samples;
    }

    private static (Color PlateColor, Color BorderColor, AdaptiveControlPalette Palette) TonalPlateForRegion(
        List<Rgb> samples,
        bool dark,
        bool disableTransparency,
        Rgb? veilBase = null,
        double veilOpacity = 0)
    {
        IReadOnlyCollection<Rgb> effectiveSamples = veilBase is { } vb && veilOpacity > 0
            ? samples.Select(s => Wcag.CompositeOver(vb, veilOpacity, s)).ToList()
            : samples;
        var (rgb, alpha, palette) = AdaptiveContrastEngine.ComputeTonalShellPlate(effectiveSamples, dark, disableTransparency);
        var (rimRgb, rimAlpha) = AdaptiveContrastEngine.ComputeTonalPlateBorder(rgb, dark);
        return (Color.FromArgb(alpha, rgb.R, rgb.G, rgb.B), Color.FromArgb(rimAlpha, rimRgb.R, rimRgb.G, rimRgb.B), palette);
    }

    /// <summary>Updates tonal shell plate fills + 1 DIP tonal rims and adapts all rail, top-bar, and tree foregrounds for WCAG AA contrast.</summary>
    private void ApplyChromeContrast(AppearanceSettings ap, bool dark)
    {
        LeftActivityRail.Background = _railPlateColor is { } rc ? new SolidColorBrush(rc) : Helpers.ThemeResolver.Brush("SkaldaShellPlateBackground", dark);
        LeftActivityRail.BorderBrush = _railPlateBorderColor is { } rbc ? new SolidColorBrush(rbc) : Helpers.ThemeResolver.Brush("SkaldaPlateStroke", dark);
        LeftActivityRail.BorderThickness = new Thickness(1);
        TitleRightPlate.Background = _topRightPlateColor is { } trc ? new SolidColorBrush(trc) : Helpers.ThemeResolver.Brush("SkaldaShellPlateBackground", dark);
        TitleRightPlate.BorderBrush = _topRightPlateBorderColor is { } trbc ? new SolidColorBrush(trbc) : Helpers.ThemeResolver.Brush("SkaldaPlateStroke", dark);
        TitleRightPlate.BorderThickness = new Thickness(1);

        var railControls = RailButtons();
        if (_railPlatePalette is { } rpp)
        {
            foreach (var b in railControls) Helpers.Toolbar.SetCustomSurface(b, rpp);
        }
        else
        {
            foreach (var b in railControls) Helpers.Toolbar.ClearCustomSurface(b, dark);
        }

        if (_topCenterPalette is { } cp)
            Helpers.Toolbar.SetCustomSurface(AddTabButton, cp);
        else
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

        var sidebarTreeControls = new Microsoft.UI.Xaml.Controls.Button[] { NewMenuButton, NewPageButton };
        if (_sidebarPalette is { } sp)
        {
            foreach (var b in sidebarTreeControls) Helpers.Toolbar.SetCustomSurface(b, sp);
            var secBrush = Helpers.ThemeResolver.ToBrush(sp.SecondaryText);
            var priBrush = Helpers.ThemeResolver.ToBrush(sp.PrimaryText);
            FavoritesHeader.Foreground = secBrush;
            WorkspaceHeader.Foreground = secBrush;
            RemoteSectionsHeader.Foreground = secBrush;
            PagesTree.Foreground = priBrush;
            FavoritesList.Foreground = priBrush;
            ProfileAvatarText.Foreground = _railPlatePalette is { } fpp ? Helpers.ThemeResolver.ToBrush(fpp.PrimaryText) : priBrush;
            RefreshRemoteSectionsContrast(sp, dark);
        }
        else
        {
            foreach (var b in sidebarTreeControls) Helpers.Toolbar.ClearCustomSurface(b, dark);
            var secBrush = Helpers.ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);
            var priBrush = Helpers.ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
            FavoritesHeader.Foreground = secBrush;
            WorkspaceHeader.Foreground = secBrush;
            RemoteSectionsHeader.Foreground = secBrush;
            PagesTree.Foreground = priBrush;
            FavoritesList.Foreground = priBrush;
            ProfileAvatarText.Foreground = _railPlatePalette is { } fpp ? Helpers.ThemeResolver.ToBrush(fpp.PrimaryText) : priBrush;
            RefreshRemoteSectionsContrast(null, dark);
        }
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

    /// <summary>One procedural noise bitmap at the maximum grain; the slider only changes its opacity.</summary>
    private void EnsureGrain()
    {
        if (_grain is not null) return;
        const int size = 2048;
        var pixels = Grain.Create(size, ThemeSpec.MaxGrain, seed: 7);
        _grain = new WriteableBitmap(size, size);
        using var stream = _grain.PixelBuffer.AsStream();
        stream.Write(pixels, 0, pixels.Length);
    }

    // ------------------------------------------------------------------ sidebar and popups

    internal Brush FloatingSidebarBrush(AppearanceSettings ap, bool dark)
    {
        var solid = SolidBase(dark);
        if (!ap.Gradient.Enabled) return new SolidColorBrush(solid);
        var surf = GradientEngine.Generate(ap.Gradient, dark).Surface;
        var mixed = ColorSpace.Mix(surf, new Rgb(solid.R, solid.G, solid.B), 0.25);
        return new SolidColorBrush(ToColor(mixed));
    }

    /// <summary>Translucent: the window material (and gradient) shows through. Otherwise a veil of the base color softens it.</summary>
    private Brush? SidebarBrush()
    {
        var ap = ViewModel.Appearance;
        var dark = IsResolvedDark;
        var c = SolidBase(dark);
        // On Windows 10 (non-Mica solid fallback) or DisableTransparency: keep crisp opaque Concept A surface (zero muddy gray wash)
        if (ap.DisableTransparency || _effectiveSolidSurface) return ap.Gradient.Enabled ? null : new SolidColorBrush(c);
        if (ap.TranslucentSidebar) return null;
        return new SolidColorBrush(ap.Gradient.Enabled ? Color.FromArgb(153, c.R, c.G, c.B) : c);
    }

    private static Brush PopupBrush(bool translucent, bool dark)
    {
        var ladder = ConceptATokens.ForTheme(dark);
        var cardColor = ToColor(ladder.ElevatedCard);
        return translucent
            ? new AcrylicBrush
            {
                TintColor = dark ? Color.FromArgb(255, 0x2A, 0x24, 0x1F) : Color.FromArgb(255, 0xF3, 0xED, 0xE3),
                TintOpacity = 0.62, TintLuminosityOpacity = 0.84, FallbackColor = cardColor,
            }
            : new SolidColorBrush(cardColor);
    }

    private void ApplyPopupMaterial(AppearanceSettings ap, bool dark)
    {
        var translucent = ap.TranslucentPopups && !ap.DisableTransparency && !_effectiveSolidSurface;
        var popup = PopupBrush(translucent, dark);
        SearchPanelBorder.Background = popup;
        TrashPanelBorder.Background = popup;
        var fullPalette = ap.Gradient.Enabled ? GradientEngine.Generate(ap.Gradient, dark) : null;
        SettingsOverlay.SetNavBackground(_gradientBrush is { } g && ap.Gradient.Enabled ? g : popup, ap.Gradient.Enabled ? _navPalette : null, fullPalette, dark);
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
