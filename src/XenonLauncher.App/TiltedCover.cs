using System.Windows;
using System.Windows.Media;

namespace XenonLauncher.App;

/// <summary>
/// A cover drawn as if it were turned a little towards the middle of the screen (the Galeria look): the edge away from the middle keeps its full height
/// and the edge near the middle is shorter, and the whole is a bit narrower. WPF has no perspective for flat elements, so the picture is cut in thin vertical
/// strips, each drawn with its own height; the corners are rounded by clipping to the outline widened by a round pen.
/// <see cref="Tilt"/>: 0 flat, -1 a cover on the left of the one in focus (its outer edge is the left one), +1 one on the right.
/// </summary>
public sealed class TiltedCover : FrameworkElement
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(nameof(Source), typeof(ImageSource), typeof(TiltedCover),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(TiltedCover),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty DimProperty = DependencyProperty.Register(nameof(Dim), typeof(bool), typeof(TiltedCover),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TiltProperty = DependencyProperty.Register(nameof(Tilt), typeof(double), typeof(TiltedCover),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public ImageSource? Source { get => (ImageSource?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public bool Dim { get => (bool)GetValue(DimProperty); set => SetValue(DimProperty, value); }
    public double Tilt { get => (double)GetValue(TiltProperty); set => SetValue(TiltProperty, value); }

    private const double Radius = 22;
    private const int Strips = 22;
    private static readonly Brush DimBrush = Frozen(Color.FromArgb(0xA0, 0x06, 0x08, 0x0C));

    private static Brush Frozen(Color color) { var b = new SolidColorBrush(color); b.Freeze(); return b; }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 4 * Radius || h < 4 * Radius) return;
        var t = Math.Clamp(Tilt, -1, 1);
        var a = Math.Abs(t);
        var near = h * (1 - 0.17 * a);          // height of the edge near the middle of the screen
        var width = w * (1 - 0.16 * a);
        var x0 = (w - width) / 2;
        double hl = t < 0 ? h : near, hr = t < 0 ? near : h; // heights of the left and right edges

        // Outline: the polygon pulled in by the radius, then widened by a round pen of twice the radius, gives a polygon with rounded corners.
        var inner = new StreamGeometry();
        using (var ctx = inner.Open())
        {
            ctx.BeginFigure(new Point(x0 + Radius, (h - hl) / 2 + Radius), true, true);
            ctx.LineTo(new Point(x0 + width - Radius, (h - hr) / 2 + Radius), true, false);
            ctx.LineTo(new Point(x0 + width - Radius, (h + hr) / 2 - Radius), true, false);
            ctx.LineTo(new Point(x0 + Radius, (h + hl) / 2 - Radius), true, false);
        }
        inner.Freeze();
        var pen = new Pen(Brushes.Black, Radius * 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var shape = new CombinedGeometry(GeometryCombineMode.Union, inner, inner.GetWidenedPathGeometry(pen));
        shape.Freeze();

        dc.PushClip(shape);
        if (Source is { } source && source.Width > 0 && source.Height > 0)
        {
            // UniformToFill: the part of the picture that shows (relative to the picture).
            var picture = source.Width / source.Height;
            var slot = width / h;
            var crop = picture > slot ? new Rect((1 - slot / picture) / 2, 0, slot / picture, 1) : new Rect(0, (1 - picture / slot) / 2, 1, picture / slot);
            var brush = new ImageBrush(source) { Stretch = Stretch.Fill, Viewbox = crop, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox };
            RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.LowQuality);
            for (var i = 0; i < Strips; i++)
            {
                double left = x0 + width * i / Strips, right = x0 + width * (i + 1) / Strips;
                var middle = (i + 0.5) / Strips;
                var height = hl + (hr - hl) * middle;
                // each strip is the whole picture drawn at this strip's height and cut to the strip (a pixel wider, so no seams)
                dc.PushClip(new RectangleGeometry(new Rect(left - 0.5, 0, right - left + 1, h)));
                dc.DrawRectangle(brush, null, new Rect(x0, (h - height) / 2, width, height));
                dc.Pop();
            }
        }
        else if (Fill is { } fill)
            dc.DrawRectangle(fill, null, new Rect(x0, 0, width, h));
        if (Dim) dc.DrawRectangle(DimBrush, null, new Rect(0, 0, w, h));
        dc.Pop();
    }
}
