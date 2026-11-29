using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace XenonLauncher.App;

/// <summary>Short, light transitions (opacity and a small move, both drawn by the GPU).</summary>
internal static class Motion
{
    private static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };

    /// <summary>Fades in and slides up a few pixels. Replaces any transition still running on the element.</summary>
    public static void Enter(UIElement element, double rise = 14, int milliseconds = 220)
    {
        try
        {
            element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = Ease });
            if (rise <= 0) return;
            if (element.RenderTransform is not TranslateTransform move || move.IsFrozen)
                element.RenderTransform = move = new TranslateTransform();
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(rise, 0, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = Ease });
        }
        catch { /* an animation must never break the screen */ }
    }

    /// <summary>Plain fade-in (dim behind a panel).</summary>
    public static void Fade(UIElement element, int milliseconds = 200)
    {
        try { element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = Ease }); }
        catch { }
    }

    /// <summary>The page opens with a very small zoom, centred (details of a game).</summary>
    public static void Pop(FrameworkElement element, int milliseconds = 220)
    {
        try
        {
            element.RenderTransformOrigin = new Point(0.5, 0.5);
            var scale = new ScaleTransform(0.97, 0.97);
            element.RenderTransform = scale;
            var zoom = new DoubleAnimation(0.97, 1, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = Ease };
            zoom.Completed += (_, _) => element.RenderTransform = Transform.Identity; // nothing left to render when it ends
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, zoom);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.97, 1, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = Ease });
            element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = Ease });
        }
        catch { }
    }
}
