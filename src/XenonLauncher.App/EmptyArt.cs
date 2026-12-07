using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace XenonLauncher.App;

/// <summary>
/// The small picture of an empty or failed state: a soft glowing disc with a dashed ring and one thin-line icon in the middle.
/// It only animates (a slow breathing) while it is on screen.
/// </summary>
public sealed class EmptyArt : Grid
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(nameof(Data), typeof(Geometry), typeof(EmptyArt),
        new PropertyMetadata(null, (d, e) => ((EmptyArt)d)._ico.Data = (Geometry?)e.NewValue));

    private readonly Ico _ico;
    private readonly ScaleTransform _breath = new(1, 1);

    public Geometry? Data { get => (Geometry?)GetValue(DataProperty); set => SetValue(DataProperty, value); }

    public EmptyArt()
    {
        Width = 136; Height = 136;
        HorizontalAlignment = HorizontalAlignment.Center;
        IsHitTestVisible = false;
        var ice = Color.FromRgb(0x9B, 0xE3, 0xFF);
        var accent = new SolidColorBrush(ice);

        var disc = new Ellipse
        {
            Width = 104, Height = 104,
            Fill = new RadialGradientBrush(Color.FromArgb(0x40, 0x7F, 0xD0, 0xFF), Color.FromArgb(0x0A, 0x7F, 0xD0, 0xFF)),
            Stroke = new SolidColorBrush(Color.FromArgb(0x55, ice.R, ice.G, ice.B)),
            StrokeThickness = 1.5,
            RenderTransform = _breath,
            RenderTransformOrigin = new Point(0.5, 0.5),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Color.FromRgb(0x7F, 0xD0, 0xFF), BlurRadius = 30, ShadowDepth = 0, Opacity = 0.35 },
        };
        var ring = new Ellipse
        {
            Width = 134, Height = 134,
            Stroke = new SolidColorBrush(Color.FromArgb(0x38, ice.R, ice.G, ice.B)),
            StrokeThickness = 1.5,
            StrokeDashArray = new DoubleCollection { 2, 5 },
            StrokeDashCap = PenLineCap.Round,
        };
        _ico = new Ico { Width = 46, Height = 46, Foreground = accent, StrokeWidth = 1.7 };
        Children.Add(ring);
        Children.Add(disc);
        Children.Add(_ico);

        IsVisibleChanged += (_, e) =>
        {
            if ((bool)e.NewValue)
            {
                var a = new DoubleAnimation(1, 1.06, TimeSpan.FromSeconds(2.2)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() };
                _breath.BeginAnimation(ScaleTransform.ScaleXProperty, a);
                _breath.BeginAnimation(ScaleTransform.ScaleYProperty, a);
            }
            else
            {
                _breath.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                _breath.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            }
        };
    }
}
