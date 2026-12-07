using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace XenonLauncher.App;

// The opening animation: the XENON mark and letters appear, a thin line fills, then the screen fades into the launcher. It plays once per run
// (switching between the full-screen and the desktop mode does not repeat it) and any key or button skips it.
public partial class MainWindow
{
    private static bool _splashPlayed;
    private bool _splashEnding;

    private bool SplashActive => Splash.Visibility == Visibility.Visible;

    private void PrepareSplash()
    {
        if (_splashPlayed) { Splash.Visibility = Visibility.Collapsed; return; }
        _splashPlayed = true;
        Loaded += (_, _) => PlaySplash();
    }

    private void PlaySplash()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var mark = new ScaleTransform(0.55, 0.55);
        SplashMark.RenderTransform = mark;
        SplashMark.RenderTransformOrigin = new Point(0.5, 0.5);
        var pop = new DoubleAnimation(0.55, 1, TimeSpan.FromMilliseconds(650)) { EasingFunction = new BackEase { Amplitude = 0.45, EasingMode = EasingMode.EaseOut } };
        mark.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        mark.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        SplashMark.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(450)));

        var ripple = new ScaleTransform(1, 1);
        SplashRipple.RenderTransform = ripple;
        SplashRipple.RenderTransformOrigin = new Point(0.5, 0.5);
        var grow = new DoubleAnimation(1, 2.8, TimeSpan.FromMilliseconds(1300)) { BeginTime = TimeSpan.FromMilliseconds(250), EasingFunction = ease };
        ripple.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        ripple.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        SplashRipple.BeginAnimation(OpacityProperty, new DoubleAnimation(0.55, 0, TimeSpan.FromMilliseconds(1300)) { BeginTime = TimeSpan.FromMilliseconds(250) });

        var i = 0;
        foreach (var ch in "XENON")
        {
            var move = new TranslateTransform(0, 16);
            var letter = new TextBlock
            {
                Text = ch.ToString(), FontSize = 58, FontWeight = FontWeights.Bold, Opacity = 0, Margin = new Thickness(7, 0, 7, 0),
                Foreground = (Brush)FindResource("Text"), RenderTransform = move,
            };
            SplashWord.Children.Add(letter);
            var begin = TimeSpan.FromMilliseconds(380 + i * 85);
            letter.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(420)) { BeginTime = begin });
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(480)) { BeginTime = begin, EasingFunction = ease });
            i++;
        }

        var line = new ScaleTransform(0, 1);
        SplashLine.RenderTransform = line;
        SplashLine.RenderTransformOrigin = new Point(0, 0.5);
        line.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(1300)) { BeginTime = TimeSpan.FromMilliseconds(500), EasingFunction = new SineEase() });

        var end = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2300) };
        end.Tick += (_, _) => { end.Stop(); EndSplash(); };
        end.Start();
    }

    private void EndSplash()
    {
        if (!SplashActive || _splashEnding) return;
        _splashEnding = true;
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(380));
        fade.Completed += (_, _) =>
        {
            Splash.Visibility = Visibility.Collapsed;
            DrainToasts();
            FocusContent();
        };
        Splash.BeginAnimation(OpacityProperty, fade);
    }
}
