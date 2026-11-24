using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Kerno.UI.WinUI.Helpers;

/// <summary>
/// The right-hand icon grid of the window. Its column is one Windows 11 caption button (Minimize / Maximize / Close: 46 DIP at
/// 100 %, read from the system as a third of <c>AppWindow.TitleBar.RightInset</c>). Columns are counted from the window's right
/// edge: 0 = Close, 1 = Maximize, 2 = Minimize, 3 = Redo, 4 = Undo. The page actions below line up on the same columns
/// (⋯ under Maximize, History under Minimize, Comments under Redo, Palette under Undo), so both rows share one vertical grid.
/// </summary>
public static class ShellGrid
{
    /// <summary>The standard caption button width (DIP) used until the system reports its own.</summary>
    public const double DefaultSlot = 46;

    /// <summary>The width of one grid column (DIP, before the 8K/16K root zoom).</summary>
    public static double Slot { get; private set; } = DefaultSlot;

    /// <summary>Raised when <see cref="Slot"/> changes (DPI change, another monitor).</summary>
    public static event EventHandler? Changed;

    internal static void SetSlot(double slot)
    {
        if (slot < 30 || slot > 80 || Math.Abs(slot - Slot) < 0.25) return;
        Slot = slot;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// Right padding for a row whose right edge is <paramref name="gapToWindowEdge"/> DIPs from the window's right edge, so that its
    /// last slot ends at the right edge of grid column <paramref name="column"/> (0 = Close).
    /// </summary>
    public static double RightPadding(double gapToWindowEdge, int column) => Math.Max(0, column * Slot - gapToWindowEdge);
}

/// <summary>
/// The colour of the page surface, one brush for everything that shows it: the active tab (its fill and its container in every
/// selected state), the raised sheet around the page, the page's own background and the empty state. A theme switch or a page
/// colour changes <see cref="Active"/> in place, so these never drift apart (registered as the app resource
/// <c>ActivePageSurfaceBrush</c>).
/// </summary>
public static class PageSurface
{
    /// <summary>The default page colours (Light / Dark): the same values as <c>KernoPageBackground</c> in App.xaml.</summary>
    public static readonly Color LightPage = Color.FromArgb(255, 0xFF, 0xFF, 0xFF), DarkPage = Color.FromArgb(255, 0x1E, 0x1E, 0x1E);

    public static SolidColorBrush Active { get; } = new(LightPage);

    public static Color DefaultColor(bool dark) => dark ? DarkPage : LightPage;

    /// <summary>The surface colour of a page with <paramref name="palette"/> (null = the theme's page colour).</summary>
    public static Color ColorFor(Kerno.Core.Theming.PagePalette? palette, bool dark) =>
        palette is null ? DefaultColor(dark) : Color.FromArgb(255, palette.Background.R, palette.Background.G, palette.Background.B);

    /// <summary>Points the shared brush at the selected page's colour.</summary>
    public static void SetActive(Kerno.Core.Theming.PagePalette? palette, bool dark)
    {
        var c = ColorFor(palette, dark);
        if (Active.Color != c) Active.Color = c;
    }

    internal static void Register()
    {
        if (Application.Current?.Resources is { } r) r["ActivePageSurfaceBrush"] = Active;
    }
}
