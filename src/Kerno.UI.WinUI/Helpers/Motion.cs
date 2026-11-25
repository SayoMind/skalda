using System.Numerics;
using Kerno.UI.WinUI.Services;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace Kerno.UI.WinUI.Helpers;

/// <summary>
/// The app's motion: natural, slightly springy movement that settles fast and never holds up input.
/// <para>
/// <b>Physics.</b> Every move and scale is a damped spring (<see cref="DampingRatio"/> 0.8: one small, quick overshoot, no wobble;
/// a short <see cref="SpringPeriodMs"/> so it settles in about a quarter of a second). Decorative motion (scale pop-ins, the view
/// "pill") runs as <see cref="SpringVector3NaturalMotionAnimation"/> on the composition thread. Anything that takes clicks moves
/// through a XAML <see cref="TranslateTransform"/> / <see cref="ScaleTransform"/> animated with key frames sampled from the same
/// spring equation: XAML knows that transform, so the area that takes the click moves with the pixels on every frame (a
/// composition-only "Translation" draws the content in one place while clicks land in another — the pointer bug of 0.4.1).
/// Opacity never affects hit-testing, so fades stay on the composition thread with Fluent easing.
/// </para>
/// <para>
/// <b>Speed.</b> Periods and durations are scaled by <see cref="AnimationConfigService.AnimationSpeedMultiplier"/>; at 0× (Kerno
/// animations off, or Windows "Animation effects" off) every helper applies the final state at once.
/// </para>
/// </summary>
public static class Motion
{
    public const double EnterMs = 140, PopMs = 160, SlideMs = 180, OffsetMs = 160, FadeMs = 120;

    /// <summary>Damping of every spring: 0.78–0.85 reads as alive but not jelly. 0.8 overshoots by about 1.5 %.</summary>
    public const float DampingRatio = 0.8f;

    /// <summary>
    /// The spring's undamped period at 1× speed: ω = 2π / 0.25 s ≈ 25 rad/s, so with <see cref="DampingRatio"/> 0.8 a move settles
    /// within 0.5 % in about 265 ms and is visually done well before that.
    /// </summary>
    public const double SpringPeriodMs = 250;

    private static CompositionEasingFunction Ease(Compositor c) =>
        c.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f)); // Fluent "decelerate"

    private static TimeSpan Period => TimeSpan.FromMilliseconds(SpringPeriodMs * AnimationConfigService.AnimationSpeedMultiplier);

    // ------------------------------------------------------------------ spring maths

    /// <summary>
    /// Position of a damped spring released at 1 (displacement) and settling at 0, at time <paramref name="t"/> (seconds), for an
    /// undamped angular frequency <paramref name="omega"/> and <paramref name="zeta"/> &lt; 1.
    /// </summary>
    internal static double SpringDisplacement(double t, double omega, double zeta)
    {
        var wd = omega * Math.Sqrt(1 - zeta * zeta);
        return Math.Exp(-zeta * omega * t) * (Math.Cos(wd * t) + zeta * omega / wd * Math.Sin(wd * t));
    }

    /// <summary>The time (s) for the spring to stay within 0.5 % of its rest position.</summary>
    internal static double SettleSeconds(double omega, double zeta) => Math.Log(200) / (zeta * omega);

    private static double Omega => 2 * Math.PI / (SpringPeriodMs / 1000.0 * Math.Max(0.0001, AnimationConfigService.AnimationSpeedMultiplier));

    /// <summary>Key frames of a spring from <paramref name="from"/> to <paramref name="to"/> (14 samples are smooth at 60 Hz).</summary>
    private static DoubleAnimationUsingKeyFrames SpringKeyFrames(double from, double to)
    {
        var omega = Omega;
        var total = SettleSeconds(omega, DampingRatio);
        var frames = new DoubleAnimationUsingKeyFrames { EnableDependentAnimation = false };
        const int samples = 14;
        for (var i = 0; i <= samples; i++)
        {
            var t = total * i / samples;
            var value = i == samples ? to : to + (from - to) * SpringDisplacement(t, omega, DampingRatio);
            frames.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t)), Value = value });
        }
        return frames;
    }

    // ------------------------------------------------------------------ hit-test-safe moves (XAML transforms)

    /// <summary>The element's own <see cref="TranslateTransform"/> (created when it has no render transform yet), else null.</summary>
    private static TranslateTransform? Translate(UIElement element)
    {
        switch (element.RenderTransform)
        {
            case TranslateTransform t: return t;
            case null:
            case MatrixTransform { Matrix.IsIdentity: true }:
                var created = new TranslateTransform();
                element.RenderTransform = created;
                return created;
            default: return null;
        }
    }

    private static readonly Dictionary<UIElement, Storyboard> Running = [];

    /// <summary>Stops a running spring / fade storyboard of the element (its properties return to their own values).</summary>
    public static void Stop(UIElement element)
    {
        if (Running.Remove(element, out var sb)) sb.Stop();
    }

    private static void Run(UIElement element, Storyboard sb)
    {
        if (Running.Remove(element, out var old)) old.Stop();
        Running[element] = sb;
        sb.Completed += (_, _) => { if (Running.TryGetValue(element, out var cur) && ReferenceEquals(cur, sb)) Running.Remove(element); };
        sb.Begin();
    }

    /// <summary>
    /// Puts the element <paramref name="from"/> DIPs away from its place, then lets a spring carry it back (a XAML render transform:
    /// the hit area travels with the pixels). Does nothing when animations are off.
    /// </summary>
    public static void SpringFrom(UIElement element, Vector2 from)
    {
        if (!AnimationConfigService.IsEnabled || from.LengthSquared() < 0.25f) return;
        if (Translate(element) is not { } t)
        {
            TranslateFrom(element, new Vector3(from, 0), AnimationConfigService.Duration(SlideMs));
            return;
        }
        // the transform's own value is the rest position; the key frames start at the offset
        t.X = 0;
        t.Y = 0;
        var sb = new Storyboard();
        if (Math.Abs(from.X) >= 0.5f)
        {
            var x = SpringKeyFrames(from.X, 0);
            Storyboard.SetTarget(x, t);
            Storyboard.SetTargetProperty(x, "X");
            sb.Children.Add(x);
        }
        else t.X = 0;
        if (Math.Abs(from.Y) >= 0.5f)
        {
            var y = SpringKeyFrames(from.Y, 0);
            Storyboard.SetTarget(y, t);
            Storyboard.SetTargetProperty(y, "Y");
            sb.Children.Add(y);
        }
        else t.Y = 0;
        Run(element, sb);
    }

    /// <summary>
    /// Morphs an element's size from <paramref name="from"/> to <paramref name="to"/> on the spring (a layout animation of Width and
    /// Height, so whatever the element holds and its hit area follow on every frame). <paramref name="completed"/> runs when it has
    /// settled (not when it is replaced by a newer morph); at 0× speed the element simply takes its new size.
    /// </summary>
    public static void SpringSize(FrameworkElement element, Windows.Foundation.Size from, Windows.Foundation.Size to, Action? completed = null)
    {
        if (!AnimationConfigService.IsEnabled || Math.Abs(from.Width - to.Width) < 0.5 && Math.Abs(from.Height - to.Height) < 0.5)
        {
            completed?.Invoke();
            return;
        }
        var sb = new Storyboard();
        foreach (var (property, a, b) in new[] { ("Width", from.Width, to.Width), ("Height", from.Height, to.Height) })
        {
            var frames = SpringKeyFrames(a, b);
            frames.EnableDependentAnimation = true; // Width / Height are layout properties
            Storyboard.SetTarget(frames, element);
            Storyboard.SetTargetProperty(frames, property);
            sb.Children.Add(frames);
        }
        sb.Completed += (_, _) =>
        {
            if (!Running.TryGetValue(element, out var current) || !ReferenceEquals(current, sb)) return;
            sb.Stop();
            completed?.Invoke();
        };
        Run(element, sb);
    }

    /// <summary>
    /// Grows an interactive element from <paramref name="fromScaleX"/> × <paramref name="fromScaleY"/> to its full size on a spring
    /// (a XAML scale transform around <paramref name="origin"/>, so clicks follow), fading in at the same time (a new tab, a menu).
    /// </summary>
    public static void Grow(FrameworkElement element, double fromScaleX, double fromScaleY = 1, Windows.Foundation.Point? origin = null)
    {
        if (!AnimationConfigService.IsEnabled) return;
        if (element.RenderTransform is not (null or ScaleTransform)) { FadeIn(element); return; }
        var scale = element.RenderTransform as ScaleTransform ?? new ScaleTransform();
        element.RenderTransform = scale;
        element.RenderTransformOrigin = origin ?? new Windows.Foundation.Point(0.5, 0.5);
        var sb = new Storyboard();
        foreach (var (prop, from) in new[] { ("ScaleX", fromScaleX), ("ScaleY", fromScaleY) })
        {
            if (Math.Abs(from - 1) < 0.001) continue;
            var a = SpringKeyFrames(from, 1);
            Storyboard.SetTarget(a, scale);
            Storyboard.SetTargetProperty(a, prop);
            sb.Children.Add(a);
        }
        FadeIn(element);
        Run(element, sb);
    }

    /// <summary>
    /// Shrinks and fades an element out, then calls <paramref name="done"/> (closing a tab: the strip closes the gap after it).
    /// With animations off <paramref name="done"/> runs at once.
    /// </summary>
    public static void ShrinkOut(FrameworkElement element, Action done, double baseMs = 110)
    {
        if (!AnimationConfigService.IsEnabled || element.RenderTransform is not (null or ScaleTransform)) { done(); return; }
        var scale = element.RenderTransform as ScaleTransform ?? new ScaleTransform();
        element.RenderTransform = scale;
        element.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
        var duration = AnimationConfigService.Duration(baseMs);
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var sb = new Storyboard();
        var sx = new DoubleAnimation { To = 0.82, Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(sx, scale);
        Storyboard.SetTargetProperty(sx, "ScaleX");
        var fade = new DoubleAnimation { To = 0, Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(fade, element);
        Storyboard.SetTargetProperty(fade, "Opacity");
        sb.Children.Add(sx);
        sb.Children.Add(fade);
        element.IsHitTestVisible = false;
        var finished = false;
        void Finish()
        {
            if (finished) return;
            finished = true;
            done();
        }
        sb.Completed += (_, _) => Finish();
        Run(element, sb);
    }

    /// <summary>
    /// Fade in and rise by <paramref name="dy"/> DIPs (page, tab and settings content). The rise is a spring on a XAML transform;
    /// the fade is on the composition thread.
    /// </summary>
    public static void Enter(UIElement element, float dy = 8, double baseMs = EnterMs)
    {
        if (!AnimationConfigService.IsEnabled) return;
        FadeIn(element, baseMs);
        if (Math.Abs(dy) >= 0.5f) SpringFrom(element, new Vector2(0, dy));
    }

    /// <summary>Fades an element in on the composition thread (opacity never changes hit-testing).</summary>
    public static void FadeIn(UIElement element, double baseMs = FadeMs)
    {
        if (!AnimationConfigService.IsEnabled) return;
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var c = visual.Compositor;
            var fade = c.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0f, 0f);
            fade.InsertKeyFrame(1f, 1f, Ease(c));
            fade.Duration = AnimationConfigService.Duration(baseMs);
            visual.StartAnimation("Opacity", fade);
        }
        catch (Exception) { /* no composition visual yet: shown without animation */ }
    }

    /// <summary>
    /// Shows or hides an element by fading it (110–160 ms at 1×). Hidden means transparent and not hit-testable, so a hidden
    /// button never catches a click; it keeps its place in the layout (nothing around it moves).
    /// </summary>
    public static void FadeTo(UIElement element, bool visible, double baseMs = FadeMs, float riseWhenShown = 0)
    {
        element.IsHitTestVisible = visible;
        var to = visible ? 1f : 0f;
        var duration = AnimationConfigService.Duration(baseMs);
        if (duration == TimeSpan.Zero) { StopFade(element); element.Opacity = to; return; }
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            // the XAML opacity stays 1 while the composition opacity does the fading
            if (element.Opacity < 1) { visual.Opacity = (float)element.Opacity; element.Opacity = 1; }
            var anim = visual.Compositor.CreateScalarKeyFrameAnimation();
            anim.InsertKeyFrame(1f, to, Ease(visual.Compositor));
            anim.Duration = duration;
            visual.StartAnimation("Opacity", anim);
            if (visible && Math.Abs(riseWhenShown) >= 0.5f) SpringFrom(element, new Vector2(0, riseWhenShown));
        }
        catch (Exception) { element.Opacity = to; }
    }

    private static void StopFade(UIElement element)
    {
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            visual.StopAnimation("Opacity");
            visual.Opacity = 1;
        }
        catch (Exception) { }
    }

    /// <summary>
    /// Fades an element out, then runs <paramref name="done"/> and restores its opacity (a toggle closing, output being cleared).
    /// With animations off <paramref name="done"/> runs at once.
    /// </summary>
    public static void FadeOutThen(UIElement element, double baseMs, Action done)
    {
        var duration = AnimationConfigService.Duration(baseMs);
        if (duration == TimeSpan.Zero) { done(); return; }
        var fade = new DoubleAnimation { To = 0, Duration = duration, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        Storyboard.SetTarget(fade, element);
        Storyboard.SetTargetProperty(fade, "Opacity");
        var sb = new Storyboard();
        sb.Children.Add(fade);
        sb.Completed += (_, _) =>
        {
            done();
            sb.Stop(); // back to the element's own opacity
        };
        Run(element, sb);
    }

    /// <summary>
    /// Puts the element <paramref name="from"/> DIPs away at once, then a XAML translation transition carries it back (used where
    /// the element already owns a render transform).
    /// </summary>
    public static void TranslateFrom(UIElement element, Vector3 from, TimeSpan duration)
    {
        element.TranslationTransition = null;
        element.Translation = from;
        var transition = new Vector3Transition { Duration = duration };
        element.DispatcherQueue?.TryEnqueue(() =>
        {
            element.TranslationTransition = transition;
            element.Translation = Vector3.Zero;
        });
    }

    /// <summary>Slides an interactive element in from <paramref name="fromDx"/> DIPs away (the floating sidebar), hit area included.</summary>
    public static void SlideInX(UIElement element, float fromDx, double baseMs = SlideMs) => SpringFrom(element, new Vector2(fromDx, 0));

    /// <summary>
    /// Springs from 0.96 to full size and fades in, around the element's centre (menus, flyouts, dialogs, the emoji picker). The
    /// content of a flyout is not hit-tested until it is shown, and the scale differs from 1 by under 4 % for a few frames.
    /// </summary>
    public static void Pop(FrameworkElement element, double baseMs = PopMs)
    {
        if (!AnimationConfigService.IsEnabled) return;
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var c = visual.Compositor;
            visual.CenterPoint = new Vector3((float)element.ActualWidth / 2, (float)element.ActualHeight / 2, 0);
            var scale = c.CreateSpringVector3Animation();
            scale.InitialValue = new Vector3(0.96f, 0.96f, 1);
            scale.FinalValue = Vector3.One;
            scale.DampingRatio = DampingRatio;
            scale.Period = Period;
            visual.StartAnimation("Scale", scale);
            var fade = c.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0f, 0f);
            fade.InsertKeyFrame(1f, 1f, Ease(c));
            fade.Duration = AnimationConfigService.Duration(baseMs);
            visual.StartAnimation("Opacity", fade);
        }
        catch (Exception) { }
    }

    /// <summary>
    /// Slides a purely decorative element (the selected-view pill, which never takes clicks) horizontally from
    /// <paramref name="fromDx"/> DIPs away on a composition spring. Interactive elements use <see cref="SpringFrom"/>.
    /// </summary>
    public static void SlideFromX(UIElement element, float fromDx, double baseMs = SlideMs)
    {
        if (!AnimationConfigService.IsEnabled || Math.Abs(fromDx) < 0.5f) return;
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var c = visual.Compositor;
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            var slide = c.CreateSpringVector3Animation();
            slide.InitialValue = new Vector3(fromDx, 0, 0);
            slide.FinalValue = Vector3.Zero;
            slide.DampingRatio = DampingRatio;
            slide.Period = Period;
            visual.StartAnimation("Translation", slide);
        }
        catch (Exception) { }
    }

    /// <summary>
    /// When a decorative element moves it glides to its new place (composition offset). Not for anything that takes clicks:
    /// during the glide XAML already hit-tests at the final place.
    /// </summary>
    public static void EnableImplicitOffset(UIElement element, double baseMs = OffsetMs)
    {
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            if (!AnimationConfigService.IsEnabled) { visual.ImplicitAnimations = null; return; }
            var c = visual.Compositor;
            var offset = c.CreateSpringVector3Animation();
            offset.Target = "Offset";
            offset.FinalValue = Vector3.Zero; // replaced by the implicit FinalValue
            offset.DampingRatio = DampingRatio;
            offset.Period = Period;
            var collection = c.CreateImplicitAnimationCollection();
            collection["Offset"] = offset;
            visual.ImplicitAnimations = collection;
        }
        catch (Exception) { }
    }

    /// <summary>
    /// Shows an overlay (settings, search, trash): the scrim fades in and the panel springs up from 0.97. Hiding fades both out and
    /// collapses the overlay afterwards. Instant with animations off.
    /// </summary>
    public static void Overlay(FrameworkElement overlay, FrameworkElement? panel, bool show)
    {
        if (show)
        {
            if (overlay.Visibility == Visibility.Visible && overlay.IsHitTestVisible) return;
            if (Running.Remove(overlay, out var pending)) pending.Stop();
            overlay.Opacity = 1;
            overlay.IsHitTestVisible = true;
            overlay.Visibility = Visibility.Visible;
            FadeIn(overlay, 120);
            if (panel is not null) panel.DispatcherQueue.TryEnqueue(() => Pop(panel));
            return;
        }
        if (overlay.Visibility == Visibility.Collapsed) return;
        var duration = AnimationConfigService.Duration(110);
        if (duration == TimeSpan.Zero) { overlay.Visibility = Visibility.Collapsed; return; }
        overlay.IsHitTestVisible = false;
        var fade = new DoubleAnimation { From = 1, To = 0, Duration = duration, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        Storyboard.SetTarget(fade, overlay);
        Storyboard.SetTargetProperty(fade, "Opacity");
        var sb = new Storyboard();
        sb.Children.Add(fade);
        sb.Completed += (_, _) =>
        {
            if (overlay.IsHitTestVisible) return; // shown again meanwhile
            overlay.Visibility = Visibility.Collapsed;
            overlay.Opacity = 1;
            overlay.IsHitTestVisible = true;
        };
        Run(overlay, sb);
    }
}
