using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace XenonLauncher.App;

/// <summary>The color that gives a cover its mood: the average of its vivid pixels, kept bright enough to tint a dark screen.</summary>
public static class DominantColor
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ImageSource, object> Known = new();

    public static Color? Of(ImageSource? source)
    {
        if (source is null) return null;
        if (Known.TryGetValue(source, out var cached)) return (Color)cached; // each picture is measured once
        var color = Measure(source);
        if (color is { } c) Known.AddOrUpdate(source, c);
        return color;
    }

    private static Color? Measure(ImageSource? source)
    {
        if (source is not BitmapSource bitmap || bitmap.PixelWidth < 2 || bitmap.PixelHeight < 2) return null;
        try
        {
            var scale = 24.0 / Math.Max(bitmap.PixelWidth, bitmap.PixelHeight);
            var small = new TransformedBitmap(bitmap, new ScaleTransform(scale, scale));
            var converted = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
            int w = converted.PixelWidth, h = converted.PixelHeight, stride = w * 4;
            var pixels = new byte[stride * h];
            converted.CopyPixels(pixels, stride, 0);

            double r = 0, g = 0, b = 0, total = 0;
            for (var i = 0; i + 3 < pixels.Length; i += 4)
            {
                if (pixels[i + 3] < 128) continue;
                double pb = pixels[i], pg = pixels[i + 1], pr = pixels[i + 2];
                var max = Math.Max(pr, Math.Max(pg, pb));
                var min = Math.Min(pr, Math.Min(pg, pb));
                if (max < 1) continue;
                var saturation = (max - min) / max;
                var weight = saturation * saturation * (max / 255) + 0.02; // vivid, bright pixels count most
                r += pr * weight; g += pg * weight; b += pb * weight; total += weight;
            }
            if (total <= 0) return null;
            return Normalize(r / total, g / total, b / total);
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException or System.IO.IOException)
        {
            return null;
        }
    }

    /// <summary>A color from hue (0-360), saturation and value (0-1).</summary>
    public static Color FromHsv(double hue, double saturation, double value)
    {
        hue = (hue % 360 + 360) % 360;
        var c = value * saturation;
        var x = c * (1 - Math.Abs(hue / 60 % 2 - 1));
        var m = value - c;
        (double R, double G, double B) = hue switch
        {
            < 60 => (c, x, 0d),
            < 120 => (x, c, 0d),
            < 180 => (0d, c, x),
            < 240 => (0d, x, c),
            < 300 => (x, 0d, c),
            _ => (c, 0d, x),
        };
        return Color.FromRgb((byte)((R + m) * 255), (byte)((G + m) * 255), (byte)((B + m) * 255));
    }

    /// <summary>Same hue, but never gray and never too dark or too bright to tint the dark background.</summary>
    private static Color Normalize(double r, double g, double b)
    {
        r /= 255; g /= 255; b /= 255;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;
        double hue = 0;
        if (delta > 0)
        {
            if (max == r) hue = ((g - b) / delta) % 6;
            else if (max == g) hue = (b - r) / delta + 2;
            else hue = (r - g) / delta + 4;
            hue *= 60;
            if (hue < 0) hue += 360;
        }
        var saturation = Math.Clamp(max <= 0 ? 0 : delta / max, 0.45, 0.9);
        var value = Math.Clamp(max, 0.6, 0.95);
        // HSV -> RGB
        var c = value * saturation;
        var x = c * (1 - Math.Abs(hue / 60 % 2 - 1));
        var m = value - c;
        (double R, double G, double B) = hue switch
        {
            < 60 => (c, x, 0d),
            < 120 => (x, c, 0d),
            < 180 => (0d, c, x),
            < 240 => (0d, x, c),
            < 300 => (x, 0d, c),
            _ => (c, 0d, x),
        };
        return Color.FromRgb((byte)((R + m) * 255), (byte)((G + m) * 255), (byte)((B + m) * 255));
    }
}
