using System.Numerics;
using Kerno.UI.WinUI.Services;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace Kerno.UI.WinUI.Helpers;

/// <summary>
/// GPU animations on the composition layer (they run off the UI thread and never block input): an entrance (fade +
/// 6–8 DIP rise), a pop-in for menus and dialogs (scale 0.96 → 1 + fade), a horizontal slide (the view "pill"), and
/// implicit offset animations for items that move. Fluent easing; durations come from <see cref="AnimationConfigService"/>
/// and every helper does nothing when animations are off.
/// </summary>
public static class Motion
{
    public const double EnterMs = 140, PopMs = 160, SlideMs = 180, OffsetMs = 160;

    private static CompositionEasingFunction Ease(Compositor c) =>
        c.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f)); // Fluent "decelerate"

    /// <summary>Fade in and rise by <paramref name="dy"/> DIPs (page, tab and settings content).</summary>
    public static void Enter(UIElement element, float dy = 8, double baseMs = EnterMs)
    {
        if (!AnimationConfigService.IsEnabled) return;
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var c = visual.Compositor;
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            var duration = AnimationConfigService.Duration(baseMs);
            var fade = c.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0f, 0f);
            fade.InsertKeyFrame(1f, 1f, Ease(c));
            fade.Duration = duration;
            var rise = c.CreateVector3KeyFrameAnimation();
            rise.InsertKeyFrame(0f, new Vector3(0, dy, 0));
            rise.InsertKeyFrame(1f, Vector3.Zero, Ease(c));
            rise.Duration = duration;
            visual.StartAnimation("Opacity", fade);
            visual.StartAnimation("Translation", rise);
        }
        catch (Exception) { /* an element without a composition visual yet: show it without animation */ }
    }

    /// <summary>Scale from 0.96 and fade in, around the element's centre (menus, flyouts, dialogs, the emoji picker).</summary>
    public static void Pop(FrameworkElement element, double baseMs = PopMs)
    {
        if (!AnimationConfigService.IsEnabled) return;
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var c = visual.Compositor;
            visual.CenterPoint = new Vector3((float)element.ActualWidth / 2, (float)element.ActualHeight / 2, 0);
            var duration = AnimationConfigService.Duration(baseMs);
            var scale = c.CreateVector3KeyFrameAnimation();
            scale.InsertKeyFrame(0f, new Vector3(0.96f, 0.96f, 1));
            scale.InsertKeyFrame(1f, Vector3.One, Ease(c));
            scale.Duration = duration;
            var fade = c.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0f, 0f);
            fade.InsertKeyFrame(1f, 1f, Ease(c));
            fade.Duration = duration;
            visual.StartAnimation("Scale", scale);
            visual.StartAnimation("Opacity", fade);
        }
        catch (Exception) { }
    }

    /// <summary>Slides an element horizontally from <paramref name="fromDx"/> DIPs away to its place (the selected-view pill).</summary>
    public static void SlideFromX(UIElement element, float fromDx, double baseMs = SlideMs)
    {
        if (!AnimationConfigService.IsEnabled || Math.Abs(fromDx) < 0.5f) return;
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var c = visual.Compositor;
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            var slide = c.CreateVector3KeyFrameAnimation();
            slide.InsertKeyFrame(0f, new Vector3(fromDx, 0, 0));
            slide.InsertKeyFrame(1f, Vector3.Zero, Ease(c));
            slide.Duration = AnimationConfigService.Duration(baseMs);
            visual.StartAnimation("Translation", slide);
        }
        catch (Exception) { }
    }

    /// <summary>When the element moves (items re-ordered, a toggle opened above it) it glides to its new place.</summary>
    public static void EnableImplicitOffset(UIElement element, double baseMs = OffsetMs)
    {
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            if (!AnimationConfigService.IsEnabled) { visual.ImplicitAnimations = null; return; }
            var c = visual.Compositor;
            var offset = c.CreateVector3KeyFrameAnimation();
            offset.Target = "Offset";
            offset.InsertExpressionKeyFrame(1f, "this.FinalValue", Ease(c));
            offset.Duration = AnimationConfigService.Duration(baseMs);
            var collection = c.CreateImplicitAnimationCollection();
            collection["Offset"] = offset;
            visual.ImplicitAnimations = collection;
        }
        catch (Exception) { }
    }
}
