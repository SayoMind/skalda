using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Skalda.UI.WinUI.Helpers;

/// <summary>
/// The right-hand icon grid of the window. Every chrome and page-action button uses a uniform 36×36 DIP square slot with 4 DIP
/// spacing so the page action row below aligns flush with the window's Close (×) button edge above.
/// </summary>
public static class ShellGrid
{
    /// <summary>The uniform button width (DIP) used across window controls and page actions.</summary>
    public const double DefaultSlot = 36;

    /// <summary>Uniform spacing (DIP) between adjacent shell buttons.</summary>
    public const double ColumnSpacing = 4;

    /// <summary>The width of one grid column (DIP).</summary>
    public static double Slot { get; private set; } = DefaultSlot;

    /// <summary>Distance in DIPs from the right edge of the window Close button to the right edge of the window.</summary>
    public static double TrailingEdgeOffset { get; private set; } = 8;

    /// <summary>Distance in DIPs from the trailing edge of RootGrid to the horizontal center of the window Maximize button.</summary>
    public static double MaximizeCenterFromTrailing { get; private set; } = 66;

    /// <summary>Raised when <see cref="Slot"/>, <see cref="TrailingEdgeOffset"/>, or <see cref="MaximizeCenterFromTrailing"/> changes.</summary>
    public static event EventHandler? Changed;

    internal static void SetSlot(double slot)
    {
        if (slot < 30 || slot > 80 || Math.Abs(slot - Slot) < 0.25) return;
        Slot = slot;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    internal static void SetTrailingEdgeOffset(double offset)
    {
        if (offset < 0 || offset > 64 || Math.Abs(offset - TrailingEdgeOffset) < 0.25) return;
        TrailingEdgeOffset = offset;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    internal static void SetMaximizeCenterFromTrailing(double offset)
    {
        if (offset < 40 || offset > 240 || Math.Abs(offset - MaximizeCenterFromTrailing) < 0.25) return;
        MaximizeCenterFromTrailing = offset;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// Right padding for a row whose right edge is <paramref name="gapToWindowEdge"/> DIPs from the window's right edge,
    /// keeping its last button flush with the Close button's right edge.
    /// </summary>
    public static double RightPadding(double gapToWindowEdge) => Math.Max(0, TrailingEdgeOffset - gapToWindowEdge);
}

/// <summary>
/// The colour of the page surface, one brush for everything that shows it: the active tab (its fill and its container in every
/// selected state), the raised sheet around the page, the page's own background and the empty state. A theme switch or a page
/// colour changes <see cref="Active"/> in place, so these never drift apart (registered as the app resource
/// <c>ActivePageSurfaceBrush</c>).
/// </summary>
public static class PageSurface
{
    /// <summary>Concept A default paper colours (Light #FAF7F1 / Dark #25201C): identical to <c>SkaldaPageBackground</c> in App.xaml.</summary>
    public static readonly Color LightPage = Color.FromArgb(255, 0xFA, 0xF7, 0xF1), DarkPage = Color.FromArgb(255, 0x25, 0x20, 0x1C);

    public static SolidColorBrush Active { get; } = new(LightPage);

    /// <summary>Tracks the window's effective theme so code-behind helpers resolve brushes for the live theme rather than startup OS theme.</summary>
    public static bool IsDark { get; private set; }

    public static void SetTheme(bool dark) => IsDark = dark;

    /// <summary>Resolves a theme brush from the <c>Light</c> or <c>Dark</c> theme dictionary with safe Fluent 2 fallbacks.</summary>
    public static Brush ThemeBrush(string key, bool dark) => ThemeResolver.Brush(key, dark);

    public static Color DefaultColor(bool dark) => dark ? DarkPage : LightPage;

    /// <summary>The surface colour of a page with <paramref name="palette"/> (null = the theme's page colour).</summary>
    public static Color ColorFor(Skalda.Core.Theming.PagePalette? palette, bool dark) =>
        palette is null ? DefaultColor(dark) : Color.FromArgb(255, palette.Background.R, palette.Background.G, palette.Background.B);

    /// <summary>Points the shared brush at the selected page's colour.</summary>
    public static void SetActive(Skalda.Core.Theming.PagePalette? palette, bool dark)
    {
        var c = ColorFor(palette, dark);
        if (Active.Color != c) Active.Color = c;
    }

    internal static void Register()
    {
        if (Application.Current?.Resources is { } r) r["ActivePageSurfaceBrush"] = Active;
    }
}
