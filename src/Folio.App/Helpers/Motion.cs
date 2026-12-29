using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace Folio.App.Helpers;

/// <summary>
/// Small Composition-based motion toolkit: fluid entrances, pop-ins, hover scale
/// and slow ambient drift. Every call is defensive so animation can never break
/// the UI if composition is unavailable for an element.
/// </summary>
internal static class Motion
{
    private static CubicBezierEasingFunction EaseOut(Compositor compositor) =>
        compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f));

    private static CubicBezierEasingFunction EaseInOut(Compositor compositor) =>
        compositor.CreateCubicBezierEasingFunction(new Vector2(0.45f, 0f), new Vector2(0.55f, 1f));

    /// <summary>Fades an element in while sliding it from an offset (pixels) into place.</summary>
    public static void FadeSlideIn(FrameworkElement? element, int delayMs = 0, float fromX = 0f, float fromY = 16f, int durationMs = 420)
    {
        if (element is null || element.Visibility != Visibility.Visible)
        {
            return;
        }

        try
        {
            Visual visual = ElementCompositionPreview.GetElementVisual(element);
            Compositor compositor = visual.Compositor;
            CubicBezierEasingFunction ease = EaseOut(compositor);

            ScalarKeyFrameAnimation fade = compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0f, 0f);
            fade.InsertKeyFrame(1f, 1f, ease);
            fade.Duration = TimeSpan.FromMilliseconds(durationMs);
            if (delayMs > 0)
            {
                fade.DelayTime = TimeSpan.FromMilliseconds(delayMs);
            }

            visual.StartAnimation("Opacity", fade);

            if (fromX != 0f || fromY != 0f)
            {
                Vector3KeyFrameAnimation slide = compositor.CreateVector3KeyFrameAnimation();
                slide.InsertKeyFrame(0f, new Vector3(fromX, fromY, 0f));
                slide.InsertKeyFrame(1f, Vector3.Zero, ease);
                slide.Duration = TimeSpan.FromMilliseconds(durationMs);
                if (delayMs > 0)
                {
                    slide.DelayTime = TimeSpan.FromMilliseconds(delayMs);
                }

                visual.StartAnimation("Translation", slide);
            }
        }
        catch
        {
            // Motion is a progressive enhancement only.
        }
    }

    /// <summary>Scales an element gently from the given origin while fading it in.</summary>
    public static void PopIn(FrameworkElement? element, int delayMs = 0, float fromScale = 0.94f, int durationMs = 280)
    {
        if (element is null || element.Visibility != Visibility.Visible)
        {
            return;
        }

        try
        {
            Visual visual = ElementCompositionPreview.GetElementVisual(element);
            Compositor compositor = visual.Compositor;
            CubicBezierEasingFunction ease = EaseOut(compositor);

            float width = (float)element.ActualWidth;
            float height = (float)element.ActualHeight;
            if (width > 0f && height > 0f)
            {
                visual.CenterPoint = new Vector3(width / 2f, height / 2f, 0f);
            }

            ScalarKeyFrameAnimation fade = compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0f, 0f);
            fade.InsertKeyFrame(1f, 1f, ease);
            fade.Duration = TimeSpan.FromMilliseconds(durationMs);
            if (delayMs > 0)
            {
                fade.DelayTime = TimeSpan.FromMilliseconds(delayMs);
            }

            visual.StartAnimation("Opacity", fade);

            Vector3KeyFrameAnimation scale = compositor.CreateVector3KeyFrameAnimation();
            scale.InsertKeyFrame(0f, new Vector3(fromScale, fromScale, 1f));
            scale.InsertKeyFrame(1f, Vector3.One, ease);
            scale.Duration = TimeSpan.FromMilliseconds(durationMs);
            if (delayMs > 0)
            {
                scale.DelayTime = TimeSpan.FromMilliseconds(delayMs);
            }

            visual.StartAnimation("Scale", scale);
        }
        catch
        {
            // Motion is a progressive enhancement only.
        }
    }

    /// <summary>Smoothly eases an element's visual scale (used for hover lifts).</summary>
    public static void HoverScale(FrameworkElement? element, float targetScale, int durationMs = 200)
    {
        if (element is null)
        {
            return;
        }

        try
        {
            Visual visual = ElementCompositionPreview.GetElementVisual(element);
            float width = (float)element.ActualWidth;
            float height = (float)element.ActualHeight;
            if (width <= 0f || height <= 0f)
            {
                return;
            }

            visual.CenterPoint = new Vector3(width / 2f, height / 2f, 0f);
            Vector3 current = visual.Scale;
            Compositor compositor = visual.Compositor;
            CubicBezierEasingFunction ease = EaseOut(compositor);

            Vector3KeyFrameAnimation scale = compositor.CreateVector3KeyFrameAnimation();
            scale.InsertKeyFrame(0f, current);
            scale.InsertKeyFrame(1f, new Vector3(targetScale, targetScale, 1f), ease);
            scale.Duration = TimeSpan.FromMilliseconds(durationMs);
            visual.StartAnimation("Scale", scale);
        }
        catch
        {
            // Motion is a progressive enhancement only.
        }
    }

    /// <summary>Slow, endless drift + breathing scale for ambient background glows.</summary>
    public static void StartAmbientFloat(FrameworkElement? element, float driftX, float driftY, float scaleTo, int durationMs, int delayMs = 0)
    {
        if (element is null)
        {
            return;
        }

        try
        {
            Visual visual = ElementCompositionPreview.GetElementVisual(element);
            Compositor compositor = visual.Compositor;
            CubicBezierEasingFunction ease = EaseInOut(compositor);

            float width = (float)element.ActualWidth;
            float height = (float)element.ActualHeight;
            if (width > 0f && height > 0f)
            {
                visual.CenterPoint = new Vector3(width / 2f, height / 2f, 0f);
            }

            Vector3KeyFrameAnimation move = compositor.CreateVector3KeyFrameAnimation();
            move.InsertKeyFrame(0f, Vector3.Zero);
            move.InsertKeyFrame(0.5f, new Vector3(driftX, driftY, 0f), ease);
            move.InsertKeyFrame(1f, Vector3.Zero, ease);
            move.Duration = TimeSpan.FromMilliseconds(durationMs);
            move.IterationBehavior = AnimationIterationBehavior.Forever;
            if (delayMs > 0)
            {
                move.DelayTime = TimeSpan.FromMilliseconds(delayMs);
            }

            visual.StartAnimation("Translation", move);

            Vector3KeyFrameAnimation breathe = compositor.CreateVector3KeyFrameAnimation();
            breathe.InsertKeyFrame(0f, Vector3.One);
            breathe.InsertKeyFrame(0.5f, new Vector3(scaleTo, scaleTo, 1f), ease);
            breathe.InsertKeyFrame(1f, Vector3.One, ease);
            breathe.Duration = TimeSpan.FromMilliseconds(durationMs + 5000);
            breathe.IterationBehavior = AnimationIterationBehavior.Forever;
            if (delayMs > 0)
            {
                breathe.DelayTime = TimeSpan.FromMilliseconds(delayMs);
            }

            visual.StartAnimation("Scale", breathe);
        }
        catch
        {
            // Motion is a progressive enhancement only.
        }
    }
}
