using Skalda.Core.Diagnostics;
using Skalda.Core.Theming;
using Windows.UI.ViewManagement;

namespace Skalda.UI.WinUI.Services;

/// <summary>
/// One place for the speed of every animation. <see cref="AnimationSpeedMultiplier"/> scales the base durations
/// (120–180 ms, Core <see cref="MotionTokens"/>): 0 turns animations off, 0.5 is snappy, 1 standard, 1.5 smooth, 2 slow. It is 0 whenever the user turned
/// animations off in Skalda (Settings → Appearance → Experimental) or Windows "Animation effects" is off.
/// </summary>
public static class AnimationConfigService
{
    public static readonly IReadOnlyList<double> Speeds = [0, 0.5, 1.0, 1.5, 2.0];
    private static readonly UISettings? System = TryCreate();
    private static bool _enabled = true;
    private static double _speed = 1.0;

    private static UISettings? TryCreate()
    {
        try { return new UISettings(); }
        catch (Exception ex) { Log.Info($"UISettings not available: {ex.Message}"); return null; }
    }

    /// <summary>Windows "Animation effects" (Settings → Accessibility → Visual effects).</summary>
    public static bool SystemAnimationsEnabled
    {
        get
        {
            try { return System?.AnimationsEnabled ?? true; }
            catch (Exception) { return true; }
        }
    }

    public static bool UserEnabled => _enabled;
    public static double UserSpeed => _speed;

    /// <summary>The factor applied to every base duration (0 = no animation).</summary>
    public static double AnimationSpeedMultiplier => !_enabled || !SystemAnimationsEnabled ? 0 : _speed;

    public static bool IsEnabled => AnimationSpeedMultiplier > 0;

    public static event EventHandler? Changed;

    public static void Configure(bool enabled, double speed)
    {
        _enabled = enabled;
        _speed = Math.Clamp(speed, 0, 2);
        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>A base duration scaled by the multiplier (zero when animations are off).</summary>
    public static TimeSpan Duration(double baseMilliseconds) => TimeSpan.FromMilliseconds(baseMilliseconds * AnimationSpeedMultiplier);

    // ------------------------------------------------------------------ the canonical presets (Core MotionTokens)

    /// <summary>
    /// The start-up entrance of the main window's page: opacity + an 8 DIP rise on the composition thread, Fluent "decelerate", 160 ms
    /// at 1×. It is the reference: every other transition uses the same curve and the same base time.
    /// </summary>
    public static MotionPreset WindowEntranceAnimation => MotionTokens.WindowEntrance;

    /// <summary>
    /// Settings, Templates, Trash, Search and dialogs: opacity + scale 0.97 → 1 + a 6 DIP rise, GPU only (no layout animation), 160 ms in
    /// and 120 ms out at 1× — the same tempo as the start-up entrance.
    /// </summary>
    public static MotionPreset OverlayTransitionPreset => MotionTokens.OverlayTransition;

    /// <summary>Menus, flyouts and pickers: the overlay preset without the rise.</summary>
    public static MotionPreset FlyoutTransitionPreset => MotionTokens.FlyoutTransition;

    /// <summary>Controls revealed on hover (the cover's buttons, "Add icon"): a plain fade.</summary>
    public static MotionPreset RevealTransitionPreset => MotionTokens.RevealTransition;

    /// <summary>A preset's enter and exit times at the current speed (zero when animations are off).</summary>
    public static (TimeSpan Enter, TimeSpan Exit) Durations(MotionPreset preset) => preset.At(AnimationSpeedMultiplier);
}
