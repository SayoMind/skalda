using System.Runtime.InteropServices.WindowsRuntime;
using Kerno.Core.Localization;
using Kerno.Core.Theming;
using Kerno.UI.WinUI.Services;
using Kerno.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;

namespace Kerno.UI.WinUI;

/// <summary>Window material (Mica / Mica Alt / Acrylic / Solid), the gradient theme with its grain, and translucent panels.</summary>
public sealed partial class MainWindow
{
    private KernoBackdrop? _backdrop;
    private Brush? _gradientBrush;
    private WriteableBitmap? _grain;
    private bool _applyingAppearance;

    private static Color ToColor(Rgb c) => Color.FromArgb(255, c.R, c.G, c.B);

    /// <summary>Solid base color of the current theme (what the window shows when there is no material).</summary>
    private static Color SolidBase(bool dark) => dark ? Color.FromArgb(255, 32, 32, 32) : Color.FromArgb(255, 243, 243, 243);

    /// <summary>Applies every appearance preference at once. Cheap enough to run on each slider tick (live preview).</summary>
    internal void ApplyAppearance()
    {
        if (_applyingAppearance) return;
        _applyingAppearance = true;
        try
        {
            var ap = ViewModel.Appearance;
            var dark = RootGrid.ActualTheme == ElementTheme.Dark;
            ViewModel.Settings.ReportEffectiveTheme(dark);
            ApplyBackdrop(ap, dark);
            ApplyGradient(ap, dark);
            ApplyPopupMaterial(ap, dark);
            Sidebar.Background = ViewModel.Metrics.SidebarOverlay ? new SolidColorBrush(SolidBase(dark)) : SidebarBrush();
            RefreshAllTabColours();
        }
        finally { _applyingAppearance = false; }
    }

    // ------------------------------------------------------------------ system backdrop

    private void ApplyBackdrop(AppearanceSettings ap, bool dark)
    {
        // "Turn off transparency completely": no system backdrop at all, the window is a solid colour
        var requested = ap.DisableTransparency ? BackdropKinds.Solid : BackdropKinds.Normalize(ap.Backdrop);
        var supported = KernoBackdrop.IsSupported(requested);
        var effective = supported ? requested : BackdropKinds.Solid;
        ViewModel.Settings.ReportBackdropFallback(supported ? null : L.T("thm.unsupported", L.T(requested switch
        {
            BackdropKinds.MicaAlt => "thm.micaAlt",
            BackdropKinds.Acrylic => "thm.acrylic",
            _ => "thm.mica",
        })));

        if (effective == BackdropKinds.Solid)
        {
            if (SystemBackdrop is not null) SystemBackdrop = null;
            _backdrop = null;
            RootGrid.Background = new SolidColorBrush(SolidBase(dark));
            return;
        }

        RootGrid.Background = null;
        if (_backdrop is null || _backdrop.Kind != effective || SystemBackdrop is null)
        {
            _backdrop = new KernoBackdrop(effective);
            SystemBackdrop = _backdrop;
        }
        // With the workspace gradient the material is tinted by the gradient's surface color, so the two blend instead of fighting.
        var tint = SolidBase(dark);
        if (ap.Gradient.Enabled && ap.Gradient.Zone == GradientZone.Workspace)
            tint = ToColor(GradientEngine.Generate(ap.Gradient, dark).Surface);
        _backdrop.Update(ap.TintOpacity, ap.LuminosityOpacity, tint, SolidBase(dark), dark);
    }

    // ------------------------------------------------------------------ gradient and grain

    private void ApplyGradient(AppearanceSettings ap, bool dark)
    {
        var spec = ap.Gradient;
        if (!spec.Enabled)
        {
            ThemeLayer.Visibility = Visibility.Collapsed;
            ContentVeil.Visibility = Visibility.Collapsed;
            _gradientBrush = null;
            return;
        }

        var palette = GradientEngine.Generate(spec, dark);
        var (x0, y0, x1, y1) = GradientEngine.Endpoints(palette.AngleDegrees);
        var brush = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(x0, y0), EndPoint = new Windows.Foundation.Point(x1, y1) };
        foreach (var (offset, color) in palette.Sample(9))
            brush.GradientStops.Add(new GradientStop { Offset = offset, Color = ToColor(color) });
        GradientRect.Fill = brush;

        // The gradient is chrome only (title bar, sidebar and, in the workspace zone, the tab strip): the page itself is
        // always the opaque page color, so text never sits on a gradient.
        var frame = spec.Zone == GradientZone.Frame;
        ThemeLayer.Opacity = 1.0;
        ThemeLayer.Visibility = Visibility.Visible;
        ContentVeil.Background = new SolidColorBrush(SolidBase(dark));
        ContentVeil.Visibility = frame ? Visibility.Visible : Visibility.Collapsed;
        _gradientBrush = brush;

        if (spec.Grain > 0.0005)
        {
            EnsureGrain();
            GrainImage.Source = _grain;
            GrainImage.Opacity = Math.Clamp(spec.Grain / ThemeSpec.MaxGrain, 0, 1);
            GrainImage.Visibility = Visibility.Visible;
        }
        else GrainImage.Visibility = Visibility.Collapsed;
    }

    /// <summary>One procedural noise bitmap at the maximum grain; the slider only changes its opacity.</summary>
    private void EnsureGrain()
    {
        if (_grain is not null) return;
        const int size = 1024;
        var pixels = Grain.Create(size, ThemeSpec.MaxGrain, seed: 7);
        _grain = new WriteableBitmap(size, size);
        using var stream = _grain.PixelBuffer.AsStream();
        stream.Write(pixels, 0, pixels.Length);
    }

    // ------------------------------------------------------------------ sidebar and popups

    /// <summary>Translucent: the window material (and gradient) shows through. Otherwise a veil of the base color softens it.</summary>
    private Brush? SidebarBrush()
    {
        var ap = ViewModel.Appearance;
        var dark = RootGrid.ActualTheme == ElementTheme.Dark;
        var c = SolidBase(dark);
        // without transparency the sidebar is solid; with a gradient it shows the (opaque) gradient layer behind it
        if (ap.DisableTransparency) return ap.Gradient.Enabled ? null : new SolidColorBrush(c);
        if (ap.TranslucentSidebar) return null;
        return new SolidColorBrush(ap.Gradient.Enabled ? Color.FromArgb(153, c.R, c.G, c.B) : c);
    }

    private static Brush PopupBrush(bool translucent, bool dark)
    {
        var solid = SolidBase(dark);
        return translucent
            ? new AcrylicBrush
            {
                TintColor = dark ? Color.FromArgb(255, 44, 44, 44) : Color.FromArgb(255, 252, 252, 252),
                TintOpacity = 0.55, TintLuminosityOpacity = 0.85, FallbackColor = solid,
            }
            : new SolidColorBrush(solid);
    }

    private void ApplyPopupMaterial(AppearanceSettings ap, bool dark)
    {
        var translucent = ap.TranslucentPopups && !ap.DisableTransparency;
        var popup = PopupBrush(translucent, dark);
        SearchPanelBorder.Background = popup;
        TrashPanelBorder.Background = popup;
        // the settings menu is chrome: gradient when there is one, otherwise the popup material; its content stays opaque
        SettingsOverlay.SetNavBackground(_gradientBrush is { } g && ap.Gradient.Enabled ? g : popup);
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
                    dict["KernoPopupBackground"] = PopupBrush(translucent, isDark);
                }
            }
        }
        catch (Exception ex) { Kerno.Core.Diagnostics.Log.Warning("Could not override the menu background", ex); }
    }
}
