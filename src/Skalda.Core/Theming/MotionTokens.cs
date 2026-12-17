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
    /// <summary>The base duration of SkaldaMotion transitions at 1× speed (160–220 ms unified window).</summary>
    public const double BaseMs = 170;

    /// <summary>
    /// No transition at 1× may take longer than this: keyed fades, hover reveals, pane slides, and tab switches stay within 160–220 ms.
    /// </summary>
    public const double MaxTransitionMs = 220;

    /// <summary>Duration of workspace tree pane collapse/expand animation at 1×.</summary>
    public const double PaneSlideMs = 180;

    /// <summary>Hover-revealed affordances (cover action bar, block + / ⋮⋮ gutter, tab close ×): 160 ms ease-out.</summary>
    public const double HoverRevealMs = 160;

    /// <summary>Hover / press background fills fade in this fast.</summary>
    public const double HoverMs = 130;

    /// <summary>Exit fades when pointer leaves or overlay dismisses.</summary>
    public const double FadeMs = 120;

    /// <summary>The spring of moving elements (tabs, blocks, the work area): period at 1×, damping 0.82.</summary>
    public const double SpringPeriodMs = 240;

    public const double SpringDamping = 0.82;

    /// <summary>Unified SkaldaMotion smooth cubic-bezier ease-out curve shared by every entrance and reveal.</summary>
    public static readonly (double X1, double Y1, double X2, double Y2) Decelerate = (0.16, 1.0, 0.3, 1.0);

    /// <summary>The start-up page entrance: fade + 6 DIP rise, 170 ms.</summary>
    public static readonly MotionPreset WindowEntrance = new(170, 120, 1.0, 6);

    /// <summary>Settings, Templates, Trash, Search, dialogs: fade + scale 0.97 → 1 + 6 DIP rise, 170 ms in, 120 ms out.</summary>
    public static readonly MotionPreset OverlayTransition = new(170, 120, 0.97, 6);

    /// <summary>Menus, slash-menu, flyouts and pickers: fade + scale 0.97 → 1 + 4 DIP rise, 170 ms in, 115 ms out.</summary>
    public static readonly MotionPreset FlyoutTransition = new(170, 115, 0.97, 4);

    /// <summary>Controls that appear on hover (cover action bar, block gutter, tab close button): 160 ms fade + 4 DIP micro-shift.</summary>
    public static readonly MotionPreset RevealTransition = new(HoverRevealMs, 120, 1.0, 4);

    /// <summary>Tab content switch &amp; newly inserted editor blocks: 165 ms fade + 4 DIP micro-rise.</summary>
    public static readonly MotionPreset ContentSwitchTransition = new(165, 110, 1.0, 4);

    /// <summary>Every preset, for the consistency tests.</summary>
    public static IReadOnlyList<(string Name, MotionPreset Preset)> All { get; } =
    [
        (nameof(WindowEntrance), WindowEntrance), (nameof(OverlayTransition), OverlayTransition),
        (nameof(FlyoutTransition), FlyoutTransition), (nameof(RevealTransition), RevealTransition),
        (nameof(ContentSwitchTransition), ContentSwitchTransition),
    ];

    /// <summary>The time a damped spring with <see cref="SpringPeriodMs"/> and <see cref="SpringDamping"/> takes to come within 2 % of rest.</summary>
    public static double SpringSettleMs(double multiplier = 1)
    {
        if (multiplier <= 0) return 0;
        var omega = 2 * Math.PI / (SpringPeriodMs / 1000.0 * multiplier);
        return Math.Log(50) / (SpringDamping * omega) * 1000;
    }
}
