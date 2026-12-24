using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace XenonLauncher.App;

/// <summary>Short, light transitions (opacity and a small move, both drawn by the GPU).</summary>
internal static class Motion
{
    private static readonly IEasingFunction Ease = new QuinticEase { EasingMode = EasingMode.EaseOut };

    /// <summary>Fades in and slides up a few pixels. Replaces any transition still running on the element.</summary>
    public static void Enter(UIElement element, double rise = 14, int milliseconds = 220, bool fade = true)
    {
        try
        {
            if (fade) element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = Ease });
            else element.BeginAnimation(UIElement.OpacityProperty, null);
            if (rise <= 0) return;
            if (element.RenderTransform is not TranslateTransform move || move.IsFrozen)
                element.RenderTransform = move = new TranslateTransform();
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(rise, 0, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = Ease });
        }
        catch { /* an animation must never break the screen */ }
    }

    /// <summary>The page comes in from the side (<paramref name="fromX"/> pixels away) with an ease-out, a plain transform, no cached bitmap and no fade: both were heavy on a full-screen page.</summary>
    public static void Slide(UIElement element, double fromX, int milliseconds = 300)
    {
        try
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            if (element.RenderTransform is not TranslateTransform move || move.IsFrozen)
                element.RenderTransform = move = new TranslateTransform();
            move.BeginAnimation(TranslateTransform.YProperty, null);
            var slide = new DoubleAnimation(fromX, 0, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = Ease };
            move.BeginAnimation(TranslateTransform.XProperty, slide);
        }
        catch { /* an animation must never break the screen */ }
    }

    /// <summary>Plain fade-in (dim behind a panel).</summary>
    public static void Fade(UIElement element, int milliseconds = 200)
    {
        try { element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = Ease }); }
        catch { }
    }

    /// <summary>The game page opens with a short slide. (A zoom plus a fade of a whole full-screen page was one of the causes of stutter.)</summary>
    public static void Pop(FrameworkElement element, int milliseconds = 300) => Enter(element, 22, milliseconds, fade: false);
}
