namespace Skalda.Core.Theming;

/// <summary>
/// One transition preset: how long it takes at 1× speed, how far it rises, the scale it grows from, and how long it takes to go away.
/// Every value is scaled by the one animation speed multiplier (0× = instant).
/// </summary>
/// <param name="EnterMs">Fade-in (and scale / rise) time at 1×.</param>
/// <param name="ExitMs">Fade-out time at 1×.</param>
/// <param name="FromScale">The scale the element grows from (1 = no scale).</param>
/// <param name="RiseDip">How far below its place the element starts (DIP).</param>
public sealed record MotionPreset(double EnterMs, double ExitMs, double FromScale, double RiseDip)
{
    /// <summary>The preset's durations at a speed multiplier (0 = none).</summary>
    public (TimeSpan Enter, TimeSpan Exit) At(double multiplier) =>
        (TimeSpan.FromMilliseconds(EnterMs * Math.Max(0, multiplier)), TimeSpan.FromMilliseconds(ExitMs * Math.Max(0, multiplier)));
}

/// <summary>
/// The app's one tempo. Every transition — the start-up page entrance, Settings, Templates, Trash, Search, dialogs, flyouts, tabs, the
/// sidebar, covers and menus — is built from these numbers and scaled by one multiplier, so nothing feels slower than anything else.
/// <para>
/// The canonical curve is the start-up entrance: opacity plus a short rise on the composition thread, Fluent "decelerate"
/// (cubic-bezier 0.1, 0.9, 0.2, 1), 160 ms. Overlays use the same curve and time with a scale from 0.97 (GPU only: no layout
/// animation), and leave in 120 ms with an ease-in.
/// </para>
/// </summary>
public static class MotionTokens
{
    /// <summary>The base duration of the app's transitions at 1× speed.</summary>
    public const double BaseMs = 160;

    /// <summary>
    /// No transition at 1× may take longer than this: keyed fades and scales stay within 160 ms, and a spring (see
    /// <see cref="SpringPeriodMs"/>) comes within 2 % of rest in about 195 ms.
    /// </summary>
    public const double MaxTransitionMs = 200;

    /// <summary>Hover / press fills fade in this fast.</summary>
    public const double HoverMs = 120;

    /// <summary>Small fades (a tooltip-sized element showing or hiding).</summary>
    public const double FadeMs = 120;

    /// <summary>The spring of moving elements (tabs, the footer buttons, the work area): period at 1×, damping 0.8.</summary>
    public const double SpringPeriodMs = 250;

    public const double SpringDamping = 0.8;

    /// <summary>The Fluent "decelerate" curve shared by every entrance.</summary>
    public static readonly (double X1, double Y1, double X2, double Y2) Decelerate = (0.1, 0.9, 0.2, 1.0);

    /// <summary>The start-up page entrance (the reference every other transition matches): fade + 8 DIP rise, 160 ms.</summary>
    public static readonly MotionPreset WindowEntrance = new(BaseMs, 120, 1.0, 8);

    /// <summary>Settings, Templates, Trash, Search, dialogs: fade + scale 0.97 → 1 + 6 DIP rise, 160 ms in, 120 ms out.</summary>
    public static readonly MotionPreset OverlayTransition = new(BaseMs, 120, 0.97, 6);

    /// <summary>Menus, flyouts and pickers: the overlay preset without the rise (they open next to what was clicked).</summary>
    public static readonly MotionPreset FlyoutTransition = new(BaseMs, 120, 0.97, 0);

    /// <summary>Controls that appear on hover (the cover's buttons, "Add icon"): a plain fade.</summary>
    public static readonly MotionPreset RevealTransition = new(FadeMs, 160, 1.0, 0);

    /// <summary>Every preset, for the consistency tests.</summary>
    public static IReadOnlyList<(string Name, MotionPreset Preset)> All { get; } =
    [
        (nameof(WindowEntrance), WindowEntrance), (nameof(OverlayTransition), OverlayTransition),
        (nameof(FlyoutTransition), FlyoutTransition), (nameof(RevealTransition), RevealTransition),
    ];

    /// <summary>The time a damped spring with <see cref="SpringPeriodMs"/> and <see cref="SpringDamping"/> takes to come within 2 % of rest.</summary>
    public static double SpringSettleMs(double multiplier = 1)
    {
        if (multiplier <= 0) return 0;
        var omega = 2 * Math.PI / (SpringPeriodMs / 1000.0 * multiplier);
        return Math.Log(50) / (SpringDamping * omega) * 1000;
    }
}
