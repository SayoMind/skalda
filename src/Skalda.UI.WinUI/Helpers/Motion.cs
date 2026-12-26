using System.Numerics;
using System.Runtime.CompilerServices;
using Skalda.UI.WinUI.Services;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace Skalda.UI.WinUI.Helpers;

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
/// <b>Speed.</b> Periods and durations are scaled by <see cref="AnimationConfigService.AnimationSpeedMultiplier"/>; at 0× (Skalda
/// animations off, or Windows "Animation effects" off) every helper applies the final state at once.
/// </para>
/// </summary>
public static class Motion
{
    /// <summary>
    /// Base times at 1× (Core <see cref="Skalda.Core.Theming.MotionTokens"/>): every entrance — the start-up page, settings, overlays,
    /// menus, tabs — takes the same 160 ms on the same Fluent "decelerate" curve; small fades take 120 ms.
    /// </summary>
    public const double EnterMs = Skalda.Core.Theming.MotionTokens.BaseMs, PopMs = Skalda.Core.Theming.MotionTokens.BaseMs,
        SlideMs = Skalda.Core.Theming.MotionTokens.BaseMs, OffsetMs = Skalda.Core.Theming.MotionTokens.BaseMs, FadeMs = Skalda.Core.Theming.MotionTokens.FadeMs;

    /// <summary>Damping of every spring: 0.78–0.85 reads as alive but not jelly. 0.8 overshoots by about 1.5 %.</summary>
    public const float DampingRatio = (float)Skalda.Core.Theming.MotionTokens.SpringDamping;

    /// <summary>
    /// The spring's undamped period at 1× speed: ω = 2π / 0.25 s ≈ 25 rad/s, so with <see cref="DampingRatio"/> 0.8 a move settles
    /// within 0.5 % in about 265 ms and is visually done well before that.
    /// </summary>
    public const double SpringPeriodMs = Skalda.Core.Theming.MotionTokens.SpringPeriodMs;

    private static CompositionEasingFunction Ease(Compositor c)
    {
        var (x1, y1, x2, y2) = Skalda.Core.Theming.MotionTokens.Decelerate; // Fluent "decelerate"
        return c.CreateCubicBezierEasingFunction(new Vector2((float)x1, (float)y1), new Vector2((float)x2, (float)y2));
    }

    private static CompositionEasingFunction EaseIn(Compositor c) =>
        c.CreateCubicBezierEasingFunction(new Vector2(0.7f, 0f), new Vector2(1f, 0.5f)); // Fluent "accelerate"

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

    private static readonly ConditionalWeakTable<UIElement, Storyboard> Running = new();
    private static readonly ConditionalWeakTable<UIElement, Action> RunningCancelCallbacks = new();

    /// <summary>Stops a running spring / fade storyboard of the element (its properties return to their own values).</summary>
    public static void Stop(UIElement element)
    {
        if (Running.TryGetValue(element, out var sb))
        {
            Running.Remove(element);
            sb.Stop();
            if (RunningCancelCallbacks.TryGetValue(element, out var cancelCb))
            {
                RunningCancelCallbacks.Remove(element);
                cancelCb();
            }
        }
    }

    private static void Run(UIElement element, Storyboard sb, Action? onInterrupted = null)
    {
        if (Running.TryGetValue(element, out var old))
        {
            Running.Remove(element);
            old.Stop();
            if (RunningCancelCallbacks.TryGetValue(element, out var cancelCb))
            {
                RunningCancelCallbacks.Remove(element);
                cancelCb();
            }
        }
        Running.AddOrUpdate(element, sb);
        if (onInterrupted is not null) RunningCancelCallbacks.AddOrUpdate(element, onInterrupted);
        else RunningCancelCallbacks.Remove(element);
        sb.Completed += (_, _) =>
        {
            if (Running.TryGetValue(element, out var cur) && ReferenceEquals(cur, sb))
            {
                Running.Remove(element);
                RunningCancelCallbacks.Remove(element);
            }
        };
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
        Run(element, sb, onInterrupted: Finish);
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

    /// <summary>Fades an element in on the composition thread (opacity never changes hit-testing) and guarantees resting Opacity = 1.</summary>
    public static void FadeIn(UIElement element, double baseMs = FadeMs)
    {
        element.Opacity = 1.0;
        if (!AnimationConfigService.IsEnabled)
        {
            StopFade(element);
            return;
        }
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var c = visual.Compositor;
            visual.StopAnimation("Opacity");
            visual.Opacity = 1f;
            var fade = c.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0f, 0f);
            fade.InsertKeyFrame(1f, 1f, Ease(c));
            fade.Duration = AnimationConfigService.Duration(baseMs);
            visual.StartAnimation("Opacity", fade);
        }
        catch (Exception) { /* no composition visual yet: shown without animation */ }
    }

    /// <summary>
    /// Fast, self-healing 150 ms ease-out entrance for newly expanded TreeViewItem rows:
    /// starts from mild 0.25 opacity (never invisible 0!) and settles deterministically at Opacity = 1, Scale = 1, Translation = 0.
    /// </summary>
    public static void TreeRowReveal(UIElement element)
    {
        element.Opacity = 1.0;
        if (!AnimationConfigService.IsEnabled || element.XamlRoot is null) return;
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var c = visual.Compositor;
            visual.StopAnimation("Opacity");
            visual.Opacity = 1f;
            var fade = c.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0f, 0.25f);
            fade.InsertKeyFrame(1f, 1f, Ease(c));
            fade.Duration = AnimationConfigService.Duration(150);
            visual.StartAnimation("Opacity", fade);
        }
        catch (Exception)
        {
            element.Opacity = 1.0;
        }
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

    private sealed class BoolBox { public bool Value; }
    private static readonly ConditionalWeakTable<UIElement, CompositionScopedBatch> HoverHideBatches = new();
    private static readonly ConditionalWeakTable<UIElement, BoolBox> HoverLogicalVisible = new();

    /// <summary>
    /// Unified zero-timer SkaldaMotion hover reveal/hide (cover action bar, block + / ⋮⋮ gutter, tab close ×):
    /// smoothly animates Composition Opacity (0 ↔ 1) and micro-translation (<paramref name="hiddenOffsetDip"/> ↔ 0)
    /// over 160 ms ease-out on enter / 120 ms on exit, and switches instantly when animations are disabled in Skalda or Windows UISettings.
    /// </summary>
    public static void HoverReveal(
        UIElement element,
        bool visible,
        Vector2 hiddenOffsetDip,
        double enterMs = Skalda.Core.Theming.MotionTokens.HoverRevealMs,
        double exitMs = Skalda.Core.Theming.MotionTokens.FadeMs,
        bool keepHitTestableWhenHidden = false,
        bool isInteractive = true)
    {
        element.IsHitTestVisible = isInteractive && (visible || keepHitTestableWhenHidden);
        var wasCancellingHide = HoverHideBatches.Remove(element);
        var hadPriorState = HoverLogicalVisible.TryGetValue(element, out var priorBox);
        var priorVisible = priorBox?.Value ?? false;
        if (priorBox is not null) priorBox.Value = visible;
        else HoverLogicalVisible.AddOrUpdate(element, new BoolBox { Value = visible });

        var duration = AnimationConfigService.Duration(visible ? enterMs : exitMs);
        if (duration == TimeSpan.Zero || element.XamlRoot is null)
        {
            try
            {
                var v = ElementCompositionPreview.GetElementVisual(element);
                v.StopAnimation("Opacity");
                v.StopAnimation("Translation");
                v.Opacity = 1f;
                ElementCompositionPreview.SetIsTranslationEnabled(element, true);
                v.Properties.InsertVector3("Translation", Vector3.Zero);
            }
            catch (Exception) { }
            element.Opacity = visible ? 1.0 : 0.0;
            return;
        }

        if (hadPriorState && priorVisible == visible && !wasCancellingHide)
        {
            if (visible && element.Opacity >= 0.99) return;
            if (!visible && element.Opacity <= 0.01) return;
        }

        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var c = visual.Compositor;
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            // Always ensure "Translation" exists in visual.Properties before starting any Translation animation
            // (prevents WinUI 0xc000027b "The specified property was not found or cannot be animated. Context: Translation").
            if (visual.Properties.TryGetVector3("Translation", out _) != CompositionGetValueStatus.Succeeded)
                visual.Properties.InsertVector3("Translation", Vector3.Zero);

            if (visible)
            {
                visual.StopAnimation("Opacity");
                visual.StopAnimation("Translation");
                visual.Opacity = 1f;
                visual.Properties.InsertVector3("Translation", Vector3.Zero);
                var startOpacity = wasCancellingHide ? 0.35f : (element.Opacity < 0.99 ? 0f : 1f);
                element.Opacity = 1.0;
                if (startOpacity >= 0.99f) return;

                var ease = Ease(c);
                var fade = c.CreateScalarKeyFrameAnimation();
                fade.InsertKeyFrame(0f, startOpacity);
                fade.InsertKeyFrame(1f, 1f, ease);
                fade.Duration = duration;
                visual.StartAnimation("Opacity", fade);

                if (hiddenOffsetDip.LengthSquared() >= 0.25f)
                {
                    var slide = c.CreateVector3KeyFrameAnimation();
                    slide.InsertKeyFrame(0f, new Vector3(hiddenOffsetDip.X * (1f - startOpacity), hiddenOffsetDip.Y * (1f - startOpacity), 0f));
                    slide.InsertKeyFrame(1f, Vector3.Zero, ease);
                    slide.Duration = duration;
                    visual.StartAnimation("Translation", slide);
                }
            }
            else
            {
                if (element.Opacity < 0.01 && !wasCancellingHide) return;
                visual.StopAnimation("Opacity");
                visual.StopAnimation("Translation");
                var easeOut = Ease(c);
                var batch = c.CreateScopedBatch(CompositionBatchTypes.Animation);

                var fade = c.CreateScalarKeyFrameAnimation();
                fade.InsertKeyFrame(1f, 0f, easeOut);
                fade.Duration = duration;
                visual.StartAnimation("Opacity", fade);

                if (hiddenOffsetDip.LengthSquared() >= 0.25f)
                {
                    var slide = c.CreateVector3KeyFrameAnimation();
                    slide.InsertKeyFrame(0f, Vector3.Zero);
                    slide.InsertKeyFrame(1f, new Vector3(hiddenOffsetDip.X, hiddenOffsetDip.Y, 0f), easeOut);
                    slide.Duration = duration;
                    visual.StartAnimation("Translation", slide);
                }

                batch.End();
                HoverHideBatches.AddOrUpdate(element, batch);
                batch.Completed += (_, _) => element.DispatcherQueue?.TryEnqueue(() =>
                {
                    if (!HoverHideBatches.TryGetValue(element, out var cur) || !ReferenceEquals(cur, batch)) return;
                    HoverHideBatches.Remove(element);
                    if (HoverLogicalVisible.TryGetValue(element, out var nowBox) && nowBox.Value) return;
                    element.Opacity = 0.0;
                    try
                    {
                        visual.StopAnimation("Opacity");
                        visual.StopAnimation("Translation");
                        visual.Opacity = 1f;
                        visual.Properties.InsertVector3("Translation", Vector3.Zero);
                    }
                    catch (Exception) { }
                });
            }
        }
        catch (Exception)
        {
            element.Opacity = visible ? 1.0 : 0.0;
        }
    }

    /// <summary>
    /// Smooth GPU tab switch / newly inserted block entrance (165 ms ease-out Opacity 0 → 1 + 4 DIP micro-rise).
    /// </summary>
    public static void ContentSwitch(UIElement element)
    {
        if (!AnimationConfigService.IsEnabled || element.XamlRoot is null) return;
        Present(element, Skalda.Core.Theming.MotionTokens.ContentSwitchTransition);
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
    /// Grows from 0.97 to full size and fades in around the element's centre (menus, flyouts, dialogs, the emoji picker): the flyout
    /// preset, on the composition thread. The content of a flyout is not hit-tested until it is shown, and the scale differs from 1 by
    /// under 3 % for a few frames.
    /// </summary>
    public static void Pop(FrameworkElement element, double baseMs = PopMs) =>
        Present(element, Skalda.Core.Theming.MotionTokens.FlyoutTransition with { EnterMs = baseMs });

    /// <summary>
    /// Plays a preset's entrance on an element's composition visual: opacity 0 → 1, scale from the preset's value and a rise, all with
    /// the decelerate curve over the preset's time (× the speed multiplier). Nothing here touches layout, so the first frame is never held
    /// up and the input thread stays free. The centre of the scale follows the element's size (an expression), so it is right even on
    /// the very first frame, before XAML reports a width.
    /// </summary>
    public static void Present(UIElement element, Skalda.Core.Theming.MotionPreset preset)
    {
        element.Opacity = 1.0;
        var (enter, _) = AnimationConfigService.Durations(preset);
        if (enter == TimeSpan.Zero)
        {
            ResetVisual(element);
            return;
        }
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var c = visual.Compositor;
            visual.StopAnimation("Opacity");
            visual.StopAnimation("Scale");
            visual.StopAnimation("Translation");
            visual.Opacity = 1f;
            visual.Scale = Vector3.One;
            var ease = Ease(c);
            var fade = c.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0f, 0f);
            fade.InsertKeyFrame(1f, 1f, ease);
            fade.Duration = enter;
            visual.StartAnimation("Opacity", fade);
            if (preset.FromScale < 0.999)
            {
                var centre = c.CreateExpressionAnimation("Vector3(this.Target.Size.X * 0.5, this.Target.Size.Y * 0.5, 0)");
                visual.StartAnimation("CenterPoint", centre);
                var s = (float)preset.FromScale;
                var scale = c.CreateVector3KeyFrameAnimation();
                scale.InsertKeyFrame(0f, new Vector3(s, s, 1));
                scale.InsertKeyFrame(1f, Vector3.One, ease);
                scale.Duration = enter;
                visual.StartAnimation("Scale", scale);
            }
            if (preset.RiseDip >= 0.5)
            {
                ElementCompositionPreview.SetIsTranslationEnabled(element, true);
                visual.Properties.InsertVector3("Translation", Vector3.Zero);
                var rise = c.CreateVector3KeyFrameAnimation();
                rise.InsertKeyFrame(0f, new Vector3(0, (float)preset.RiseDip, 0));
                rise.InsertKeyFrame(1f, Vector3.Zero, ease);
                rise.Duration = enter;
                visual.StartAnimation("Translation", rise);
            }
        }
        catch (Exception) { /* no composition visual yet: shown without animation */ }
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

    /// <summary>Fast 110 ms CubicEaseOut horizontal slide on the composition thread (e.g. database active view underline).</summary>
    public static void SlideFastX(UIElement element, float fromDx, double baseMs = 110)
    {
        if (!AnimationConfigService.IsEnabled || Math.Abs(fromDx) < 0.5f) return;
        var duration = AnimationConfigService.Duration(baseMs);
        if (duration == TimeSpan.Zero) return;
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var c = visual.Compositor;
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            if (visual.Properties.TryGetVector3("Translation", out _) != CompositionGetValueStatus.Succeeded)
                visual.Properties.InsertVector3("Translation", Vector3.Zero);
            visual.StopAnimation("Translation");
            var anim = c.CreateVector3KeyFrameAnimation();
            anim.InsertKeyFrame(0f, new Vector3(fromDx, 0f, 0f));
            anim.InsertKeyFrame(1f, Vector3.Zero, Ease(c));
            anim.Duration = duration;
            visual.StartAnimation("Translation", anim);
        }
        catch (Exception) { }
    }

    /// <summary>Crisp 100 ms CubicEaseOut opacity cross-fade without layout collapse (e.g. database view switching).</summary>
    public static void FadeSwitch(UIElement element, double baseMs = 100)
    {
        element.Opacity = 1.0;
        if (!AnimationConfigService.IsEnabled) return;
        var duration = AnimationConfigService.Duration(baseMs);
        if (duration == TimeSpan.Zero) return;
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var c = visual.Compositor;
            visual.StopAnimation("Opacity");
            visual.Opacity = 1f;
            var anim = c.CreateScalarKeyFrameAnimation();
            anim.InsertKeyFrame(0f, 0.22f);
            anim.InsertKeyFrame(1f, 1f, Ease(c));
            anim.Duration = duration;
            visual.StartAnimation("Opacity", anim);
        }
        catch (Exception) { element.Opacity = 1.0; }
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

    private sealed class OverlayHideState
    {
        public int Generation;
        public bool LogicalVisible;
        public CompositionScopedBatch? Batch;
        public Microsoft.UI.Dispatching.DispatcherQueueTimer? SafetyTimer;
    }

    private static readonly ConditionalWeakTable<UIElement, OverlayHideState> OverlayStates = new();

    /// <summary>
    /// Shows an overlay (Settings, Templates, Trash, Search): the scrim fades in and the panel plays the overlay preset (opacity + scale
    /// 0.97 → 1 + a 6 DIP rise, 160 ms, decelerate) — the same tempo as the start-up entrance, entirely on the composition thread.
    /// Hiding fades the whole overlay out in 120 ms (ease-in, the panel settling to 0.98) and collapses it afterwards; it stops taking
    /// clicks at once. Instant with animations off.
    /// Includes a deterministic generation guard + failsafe collapse timer so repeated open/close cycles can never leave an overlay
    /// stuck invisible or blocking clicks.
    /// </summary>
    public static void Overlay(FrameworkElement overlay, FrameworkElement? panel, bool show, Action? onHidden = null)
    {
        var state = OverlayStates.GetOrCreateValue(overlay);
        var preset = Skalda.Core.Theming.MotionTokens.OverlayTransition;
        var (enter, exit) = AnimationConfigService.Durations(preset);

        if (show)
        {
            var wasOpen = state.LogicalVisible && overlay.Visibility == Visibility.Visible && overlay.IsHitTestVisible;
            state.Generation++;
            state.LogicalVisible = true;
            state.SafetyTimer?.Stop();
            state.SafetyTimer = null;
            state.Batch = null;
            if (Running.Remove(overlay, out var pending)) pending.Stop();
            ResetVisual(overlay);
            if (panel is not null) ResetVisual(panel);
            overlay.Opacity = 1;
            overlay.IsHitTestVisible = true;
            overlay.Visibility = Visibility.Visible;
            if (wasOpen || enter == TimeSpan.Zero) return;
            Present(overlay, Skalda.Core.Theming.MotionTokens.RevealTransition with { EnterMs = preset.EnterMs });
            if (panel is not null) Present(panel, preset);
            return;
        }

        state.Generation++;
        var hideGen = state.Generation;
        state.LogicalVisible = false;
        state.SafetyTimer?.Stop();
        state.SafetyTimer = null;
        state.Batch = null;

        void CompleteHide()
        {
            if (state.Generation != hideGen || state.LogicalVisible) return;
            state.SafetyTimer?.Stop();
            state.SafetyTimer = null;
            state.Batch = null;
            overlay.Visibility = Visibility.Collapsed;
            overlay.IsHitTestVisible = true;
            ResetVisual(overlay);
            if (panel is not null) ResetVisual(panel);
            onHidden?.Invoke();
        }

        if (overlay.Visibility == Visibility.Collapsed)
        {
            overlay.IsHitTestVisible = true;
            ResetVisual(overlay);
            if (panel is not null) ResetVisual(panel);
            onHidden?.Invoke();
            return;
        }

        overlay.IsHitTestVisible = false;
        if (exit == TimeSpan.Zero)
        {
            CompleteHide();
            return;
        }

        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(overlay);
            var c = visual.Compositor;

            // Never start an infinite ExpressionAnimation inside a ScopedBatch: set panel CenterPoint BEFORE creating the batch.
            Microsoft.UI.Composition.Visual? pv = null;
            if (panel is not null)
            {
                pv = ElementCompositionPreview.GetElementVisual(panel);
                pv.StopAnimation("CenterPoint");
                pv.CenterPoint = new Vector3((float)(panel.ActualWidth * 0.5), (float)(panel.ActualHeight * 0.5), 0f);
            }

            var batch = c.CreateScopedBatch(CompositionBatchTypes.Animation);
            state.Batch = batch;
            batch.Completed += (_, _) =>
            {
                var dq = overlay.DispatcherQueue;
                if (dq is null) return;
                dq.TryEnqueue(CompleteHide);
            };

            var fade = c.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(1f, 0f, EaseIn(c));
            fade.Duration = exit;
            visual.StartAnimation("Opacity", fade);
            if (pv is not null)
            {
                var settle = c.CreateVector3KeyFrameAnimation();
                settle.InsertKeyFrame(1f, new Vector3(0.98f, 0.98f, 1), EaseIn(c));
                settle.Duration = exit;
                pv.StartAnimation("Scale", settle);
            }
            batch.End();

            // Deterministic failsafe timer: guarantees collapse even if DirectComposition drops batch.Completed.
            if (overlay.DispatcherQueue is { } queue)
            {
                var timer = queue.CreateTimer();
                timer.Interval = exit + TimeSpan.FromMilliseconds(80);
                timer.IsRepeating = false;
                timer.Tick += (_, _) => CompleteHide();
                state.SafetyTimer = timer;
                timer.Start();
            }
        }
        catch (Exception)
        {
            CompleteHide();
        }
    }

    /// <summary>Public deterministic reset to rest: full opacity, scale = 1, translation = 0, and optionally cleared Composition clip.</summary>
    public static void ResetToRest(UIElement element, bool clearClip = false)
    {
        Stop(element);
        HoverHideBatches.Remove(element);
        HoverLogicalVisible.Remove(element);
        element.Opacity = 1.0;
        try
        {
            var v = ElementCompositionPreview.GetElementVisual(element);
            v.StopAnimation("Opacity");
            v.StopAnimation("Scale");
            v.StopAnimation("Translation");
            v.StopAnimation("Offset");
            v.StopAnimation("CenterPoint");
            v.Opacity = 1f;
            v.Scale = Vector3.One;
            if (clearClip) v.Clip = null;
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            v.Properties.InsertVector3("Translation", Vector3.Zero);
        }
        catch (Exception) { }
    }

    /// <summary>Back to rest: full opacity, no scale, no rise.</summary>
    private static void ResetVisual(UIElement element) => ResetToRest(element);

    /// <summary>
    /// Builds an overlay's visual tree before it is first needed: shown for one synchronous layout pass (fully transparent, not
    /// hit-testable, no frame is rendered in between) and collapsed again. Templates are applied and the panel is measured once, so the
    /// first opening starts animating on the very next frame instead of stalling on a cold layout of hundreds of controls.
    /// </summary>
    public static void Prewarm(FrameworkElement overlay)
    {
        if (overlay.Visibility == Visibility.Visible) return;
        var opacity = overlay.Opacity;
        var hit = overlay.IsHitTestVisible;
        try
        {
            overlay.Opacity = 0;
            overlay.IsHitTestVisible = false;
            overlay.Visibility = Visibility.Visible;
            overlay.UpdateLayout();
        }
        catch (Exception) { }
        finally
        {
            overlay.Visibility = Visibility.Collapsed;
            overlay.Opacity = opacity;
            overlay.IsHitTestVisible = hit;
        }
    }
}