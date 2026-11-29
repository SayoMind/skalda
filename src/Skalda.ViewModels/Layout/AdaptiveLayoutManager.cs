using System.Globalization;

namespace Skalda.ViewModels.Layout;

public enum LayoutMode { Compact, Standard, Expanded, Ultra }

/// <summary>
/// Everything the views need to adapt to the window: sizes are in DIPs (device-independent pixels), so Windows display
/// scaling (100–400%) is already folded in. Pure data, computed by <see cref="AdaptiveLayoutManager.Compute"/>.
/// </summary>
public sealed record LayoutMetrics(
    LayoutMode Mode,
    double WidthDip,
    double HeightDip,
    double DpiScale,
    /// <summary>Extra magnification for windows that are huge in DIPs (8K/16K at low scaling) so nothing is microscopic. 1 = none.</summary>
    double UiZoom,
    /// <summary>The sidebar floats over the content (and closes after a choice) instead of taking a column.</summary>
    bool SidebarOverlay,
    /// <summary>Toolbars collapse extra commands into an overflow menu.</summary>
    bool CompactToolbars,
    /// <summary>Column blocks stack vertically.</summary>
    bool StackColumns,
    /// <summary>The first column of tables stays visible while scrolling sideways.</summary>
    bool FreezeFirstColumn,
    /// <summary>Smallest width/height of anything clickable.</summary>
    double MinTarget,
    /// <summary>Widest comfortable text column, or <see cref="double.PositiveInfinity"/> when not limited.</summary>
    double MaxTextWidth,
    /// <summary>Horizontal page padding.</summary>
    double PagePadding,
    /// <summary>Largest sidebar width the user may drag to.</summary>
    double MaxSidebarWidth)
{
    public string ModeKey => "layout." + Mode.ToString().ToLowerInvariant();
}

/// <summary>
/// Breakpoints, from small to huge (DIPs, after Windows scaling):
/// <list type="bullet">
/// <item><b>Compact</b> — width &lt; 1366 or height &lt; 760 (1024×600 and 1280×720 windows, or 1080p at 150%): overlay sidebar, overflow toolbars, stacked columns when narrow, frozen table column.</item>
/// <item><b>Standard</b> — up to 2199 wide (1080p at 100%).</item>
/// <item><b>Expanded</b> — 2200–3199 (1440p, 4K at 125–175%).</item>
/// <item><b>Ultra</b> — 3200 and wider (4K at 100%, 8K/16K): readable column width and, above 3840 DIPs, a UI zoom.</item>
/// </list>
/// </summary>
public sealed class AdaptiveLayoutManager
{
    public const double CompactBelowWidth = 1366, CompactBelowHeight = 760, StackColumnsBelowWidth = 900;
    public const double ExpandedFromWidth = 2200, UltraFromWidth = 3200, ZoomAboveWidth = 3840, MaxZoom = 4;
    public const double MinTarget = 32;

    public static readonly double[] CommonDpiScales = [1.0, 1.25, 1.5, 1.75, 2.0, 2.5, 3.0, 3.5, 4.0];

    private bool _limitTextWidth = true, _compactDensity;
    private LayoutMetrics _current = Compute(1600, 900, 1.0, true, false);

    public LayoutMetrics Current => _current;
    public event EventHandler<LayoutMetrics>? Changed;

    public static LayoutMetrics Compute(double widthDip, double heightDip, double dpiScale, bool limitTextWidth = true, bool compactDensity = false)
    {
        widthDip = Math.Max(1, widthDip);
        heightDip = Math.Max(1, heightDip);
        dpiScale = dpiScale <= 0 ? 1 : dpiScale;

        // Very large DIP windows (an 8K screen at 100% is 7680 DIPs wide) are magnified so a 4K-sized layout fills them.
        var zoom = widthDip > ZoomAboveWidth ? Math.Min(MaxZoom, widthDip / ZoomAboveWidth) : 1.0;
        var w = widthDip / zoom;
        var h = heightDip / zoom;

        var mode = w < CompactBelowWidth || h < CompactBelowHeight ? LayoutMode.Compact
                 : w < ExpandedFromWidth ? LayoutMode.Standard
                 : w < UltraFromWidth ? LayoutMode.Expanded
                 : LayoutMode.Ultra;
        if (compactDensity && mode == LayoutMode.Standard) mode = LayoutMode.Compact;

        var compact = mode == LayoutMode.Compact;
        var maxText = !limitTextWidth ? double.PositiveInfinity
            : mode switch { LayoutMode.Compact => 900, LayoutMode.Standard => 900, LayoutMode.Expanded => 1000, _ => 1100 };

        return new LayoutMetrics(
            Mode: mode,
            WidthDip: w,
            HeightDip: h,
            DpiScale: dpiScale,
            UiZoom: zoom,
            SidebarOverlay: compact,
            CompactToolbars: compact,
            StackColumns: w < StackColumnsBelowWidth || (compact && w < 1100),
            FreezeFirstColumn: compact,
            MinTarget: MinTarget,
            MaxTextWidth: maxText,
            PagePadding: compact ? 16 : mode == LayoutMode.Standard ? 48 : 64,
            MaxSidebarWidth: mode >= LayoutMode.Expanded ? 520 : 480);
    }

    /// <summary>Recomputes from the window size in DIPs. Returns true (and raises <see cref="Changed"/>) if anything changed.</summary>
    public bool Update(double widthDip, double heightDip, double dpiScale)
    {
        var next = Compute(widthDip, heightDip, dpiScale, _limitTextWidth, _compactDensity);
        if (next == _current) return false;
        _current = next;
        Changed?.Invoke(this, next);
        return true;
    }

    /// <summary>Applies the user's appearance preferences and recomputes.</summary>
    public void Configure(bool limitTextWidth, bool compactDensity)
    {
        _limitTextWidth = limitTextWidth;
        _compactDensity = compactDensity;
        Update(_current.WidthDip * _current.UiZoom, _current.HeightDip * _current.UiZoom, _current.DpiScale);
    }

    /// <summary>Parses <c>WxH@S</c> (physical pixels and scale in percent, e.g. <c>7680x4320@250</c>) into DIPs and scale.</summary>
    public static bool TryParseViewport(string? spec, out double widthDip, out double heightDip, out double scale)
    {
        widthDip = heightDip = 0; scale = 1;
        if (string.IsNullOrWhiteSpace(spec)) return false;
        var at = spec.Split('@');
        var wh = at[0].Split('x', 'X');
        if (wh.Length != 2 || !double.TryParse(wh[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var w)
            || !double.TryParse(wh[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var h)) return false;
        if (at.Length > 1)
        {
            if (!double.TryParse(at[1].TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var pct) || pct < 50) return false;
            scale = pct / 100;
        }
        widthDip = w / scale;
        heightDip = h / scale;
        return w > 0 && h > 0;
    }
}
