using Skalda.ViewModels;
using Microsoft.UI.Xaml;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Skalda.UI.WinUI.Services;

/// <summary>
/// Single source of truth for OS and application theme resolution (<c>Light</c> vs <c>Dark</c>).
/// Eliminates WinUI 3 <see cref="ElementTheme.Default"/> ambiguity on collapsed overlays, Mica backdrops,
/// and startup resource dictionaries, and notifies subscribers live when Windows switches between Light and Dark.
/// </summary>
internal static class SystemThemeService
{
    private static readonly UISettings? UiSettings = CreateUiSettings();

    /// <summary>
    /// Optional process-level override (<c>SKALDA_SIMULATE_OS_THEME=dark|light</c>) used by automated UI verification
    /// tests so <c>theme=system</c> can be deterministically verified against both Dark OS and Light OS without mutating the user's Windows registry.
    /// </summary>
    private static bool? SimulatedSystemDark()
    {
        var env = Environment.GetEnvironmentVariable("SKALDA_SIMULATE_OS_THEME");
        if (string.Equals(env, "dark", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(env, "light", StringComparison.OrdinalIgnoreCase)) return false;
        return null;
    }

    private static UISettings? CreateUiSettings()
    {
        try
        {
            var s = new UISettings();
            s.ColorValuesChanged += (_, _) => SystemThemeChanged?.Invoke(null, EventArgs.Empty);
            return s;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Raised on a background WinRT thread whenever Windows changes its system Light/Dark color values.</summary>
    public static event EventHandler? SystemThemeChanged;

    /// <summary>
    /// Returns true when the active Windows OS app theme is Dark, computed directly from <see cref="UIColorType.Background"/>
    /// using the canonical Windows shell luminance threshold <c>(5 * G + 2 * R + B) &lt; 8 * 128</c>.
    /// </summary>
    public static bool IsSystemDark()
    {
        if (SimulatedSystemDark() is { } sim) return sim;
        try
        {
            if (UiSettings is not null)
            {
                Color bg = UiSettings.GetColorValue(UIColorType.Background);
                return (5 * bg.G + 2 * bg.R + bg.B) < 8 * 128;
            }
        }
        catch (Exception) { }

        return Application.Current?.RequestedTheme == ApplicationTheme.Dark;
    }

    /// <summary>
    /// Resolves <paramref name="themeSetting"/> (<c>"light"</c>, <c>"dark"</c>, or <c>"system"</c>) to an explicit boolean <c>isDark</c>.
    /// </summary>
    public static bool ResolveIsDark(string? themeSetting) => themeSetting switch
    {
        AppSettings.ThemeLight => false,
        AppSettings.ThemeDark => true,
        _ => IsSystemDark(),
    };

    /// <summary>
    /// Resolves <paramref name="themeSetting"/> strictly to <see cref="ElementTheme.Dark"/> or <see cref="ElementTheme.Light"/>
    /// (never returning <see cref="ElementTheme.Default"/>).
    /// </summary>
    public static ElementTheme ResolveElementTheme(string? themeSetting) =>
        ResolveIsDark(themeSetting) ? ElementTheme.Dark : ElementTheme.Light;
}
