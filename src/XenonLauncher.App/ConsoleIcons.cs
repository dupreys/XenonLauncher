using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using XenonLauncher.Core.Settings;

namespace XenonLauncher.App;

/// <summary>
/// The pictures of the console folders of the Emulados tab. They are drawn here (an original picture per kind of console: cartridge, disc, handheld,
/// arcade stick, with the console's initials) and kept as PNG files. To use another picture for a console, put a file named like the platform
/// ("n64.png", "ps1.jpg") in the "icones-consoles" folder inside the data folder: it wins over the drawn one.
/// </summary>
internal static class ConsoleIcons
{
    private const int Size = 512;

    public static string CustomDir => Path.Combine(SettingsStore.DefaultDirectory, "icones-consoles");
    private static string CacheDir => Path.Combine(SettingsStore.DefaultDirectory, "cache", "console-icons2");

    // platform -> (top colour, bottom colour, picture)
    private static readonly Dictionary<string, (string A, string B, string Motif)> Looks = new(StringComparer.OrdinalIgnoreCase)
    {
        ["nes"] = ("#C62828", "#4A0F0F", "cart"),
        ["snes"] = ("#7E57C2", "#2B1F55", "cart"),
        ["n64"] = ("#2E8B3A", "#103516", "cart"),
        ["gb"] = ("#7CA32A", "#2F4010", "handheld"),
        ["gba"] = ("#5B3FC4", "#1A1040", "handheld"),
        ["nds"] = ("#607D8B", "#1F2A30", "handheld"),
        ["mastersystem"] = ("#1E6FD0", "#0B2650", "cart"),
        ["megadrive"] = ("#2A2F3A", "#05070A", "cart"),
        ["segacd"] = ("#0F9AA8", "#053A40", "disc"),
        ["saturn"] = ("#546E7A", "#1B252A", "disc"),
        ["dreamcast"] = ("#F57C00", "#5D2200", "disc"),
        ["ps2"] = ("#2F54C7", "#0A1448", "disc"),
        ["gamecube"] = ("#7058C8", "#1D1346", "disc"),
        ["wii"] = ("#33B5F0", "#0B3C57", "disc"),
        ["wiiu"] = ("#0E8FD8", "#032E4A", "disc"),
        ["ps1"] = ("#5C7A8C", "#1B2429", "disc"),
        ["psp"] = ("#2D8BE6", "#0E2A4D", "handheld"),
        ["atari2600"] = ("#A1745F", "#3E2A22", "stick"),
        ["pcengine"] = ("#F2B01E", "#6E4A00", "cart"),
        ["lynx"] = ("#FB8C00", "#5A3200", "handheld"),
        ["neogeo"] = ("#D32F2F", "#4A0A0A", "cart"),
        ["arcade"] = ("#C2185B", "#4A0A26", "stick"),
    };

    // ES-DE systems that are not in the table: a look by the kind of console
    private static (string A, string B, string Motif) LookOf(string key)
    {
        if (Looks.TryGetValue(key, out var look)) return look;
        var name = key.StartsWith("esde:", StringComparison.OrdinalIgnoreCase) ? key[5..] : key;
        if (Looks.TryGetValue(name, out look)) return look;
        return name.ToLowerInvariant() switch
        {
            "psx" => Looks["ps1"], "genesis" => Looks["megadrive"], "megacd" => Looks["segacd"], "tg16" => Looks["pcengine"], "gbc" => Looks["gb"],
            "famicom" or "fds" => Looks["nes"], "sfc" or "snesna" => Looks["snes"], "atarilynx" => Looks["lynx"], "gamegear" => Looks["mastersystem"],
            "ps2" or "ps3" or "psp" or "psvita" or "gc" or "gamecube" or "wii" or "xbox" or "dreamcast" => ("#3F51B5", "#141B4D", "disc"),
            "switch" or "n3ds" or "3ds" or "wiiu" => ("#E53935", "#4A0F0E", "handheld"),
            _ => ("#455A64", "#151C20", "pad"),
        };
    }

    private static string Safe(string key) => string.Concat(key.Select(c => char.IsLetterOrDigit(c) ? c : '_'));

    /// <summary>The picture file of a platform (the person's own when there is one, else the drawn one, made now if it does not exist yet).</summary>
    public static string? PathFor(string key, string shortName)
    {
        var safe = Safe(key);
        try
        {
            foreach (var ext in new[] { ".png", ".jpg", ".jpeg", ".webp" })
            {
                var custom = Path.Combine(CustomDir, safe + ext);
                if (File.Exists(custom)) return custom;
                if (key.StartsWith("esde:", StringComparison.OrdinalIgnoreCase)) { custom = Path.Combine(CustomDir, Safe(key[5..]) + ext); if (File.Exists(custom)) return custom; }
            }
            var file = Path.Combine(CacheDir, safe + ".png");
            if (File.Exists(file)) return file;
            Directory.CreateDirectory(CacheDir);
            var look = LookOf(key);
            var bitmap = Draw(look.A, look.B, look.Motif, shortName, LogoOf(key));
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(file)) encoder.Save(stream);
            return file;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static Brush White(double opacity = 1) { var b = new SolidColorBrush(Color.FromArgb((byte)(255 * opacity), 255, 255, 255)); b.Freeze(); return b; }

    // The console logos shipped with the app (white wordmarks in Assets/Consoles), by platform key or by the ES-DE system name.
    private static BitmapImage? LogoOf(string key)
    {
        var name = (key.StartsWith("esde:", StringComparison.OrdinalIgnoreCase) ? key[5..] : key).ToLowerInvariant();
        name = name switch
        {
            "psx" => "ps1", "genesis" or "megadrive" or "md" => "megadrive", "megacd" => "segacd", "tg16" or "tg-16" => "pcengine", "gbc" => "gb",
            "gc" => "gamecube", "famicom" or "fds" => "nes", "sfc" or "snesna" => "snes", "atarilynx" => "lynx", "mastersystem" or "gamegear" => "mastersystem",
            "fbneo" or "mame" => "arcade", _ => name,
        };
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri($"pack://application:,,,/Assets/Consoles/{name}.png", UriKind.Absolute);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or UriFormatException or NotSupportedException or InvalidOperationException) { return null; }
    }

    private static BitmapSource Draw(string a, string b, string motif, string shortName, BitmapImage? logo)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var background = new LinearGradientBrush(C(a), C(b), new Point(0.2, 0), new Point(0.8, 1));
            dc.DrawRectangle(background, null, new Rect(0, 0, Size, Size));
            // a soft light from the top, so the flat colour does not look empty
            var shine = new RadialGradientBrush(Color.FromArgb(70, 255, 255, 255), Color.FromArgb(0, 255, 255, 255)) { Center = new Point(0.3, 0.1), GradientOrigin = new Point(0.3, 0.1), RadiusX = 0.9, RadiusY = 0.9 };
            dc.DrawRectangle(shine, null, new Rect(0, 0, Size, Size));

            if (logo is not null)
            {
                // the console's logo, centred, as big as fits
                var scale = Math.Min(400.0 / logo.PixelWidth, 300.0 / logo.PixelHeight);
                double w = logo.PixelWidth * scale, h = logo.PixelHeight * scale;
                dc.DrawImage(logo, new Rect((Size - w) / 2, (Size - h) / 2, w, h));
                goto done;
            }
            var shadow = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0));
            switch (motif)
            {
                case "cart": Cartridge(dc, shadow); break;
                case "disc": Disc(dc, shadow); break;
                case "handheld": Handheld(dc, shadow); break;
                case "stick": Stick(dc, shadow); break;
                default: Pad(dc, shadow); break;
            }

            var text = new FormattedText(shortName, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI Black, Segoe UI"), FontStyles.Normal, FontWeights.Black, FontStretches.Normal),
                shortName.Length > 3 ? 92 : 118, White(), 1.0);
            dc.DrawText(text, new Point((Size - text.Width) / 2, 342));
            done:;
        }
        var bitmap = new RenderTargetBitmap(Size, Size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static Pen Line(double w, double opacity = 1) { var p = new Pen(White(opacity), w) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze(); return p; }

    private static void Cartridge(DrawingContext dc, Brush shadow)
    {
        var body = new StreamGeometry();
        using (var g = body.Open())
        {
            g.BeginFigure(new Point(166, 70), true, true);
            g.LineTo(new Point(346, 70), true, false);
            g.LineTo(new Point(366, 96), true, false);
            g.LineTo(new Point(366, 282), true, false);
            g.LineTo(new Point(146, 282), true, false);
            g.LineTo(new Point(146, 96), true, false);
        }
        body.Freeze();
        dc.PushTransform(new TranslateTransform(6, 8)); dc.DrawGeometry(shadow, null, body); dc.Pop();
        dc.DrawGeometry(White(0.92), null, body);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)), null, new Rect(172, 108, 168, 100), 8, 8);   // the label
        dc.DrawRoundedRectangle(null, Line(5, 0.55), new Rect(186, 122, 140, 72), 6, 6);
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), null, new Rect(176, 246, 160, 18));                 // the contacts
        for (var x = 184; x < 330; x += 16) dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), null, new Rect(x, 249, 8, 12));
    }

    private static void Disc(DrawingContext dc, Brush shadow)
    {
        var c = new Point(256, 176);
        dc.DrawEllipse(shadow, null, new Point(c.X + 6, c.Y + 8), 118, 118);
        dc.DrawEllipse(White(0.92), null, c, 118, 118);
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(60, 0, 0, 0)), null, c, 62, 62);
        dc.DrawEllipse(null, Line(4, 0.6), c, 84, 84);
        dc.DrawEllipse(White(0.95), null, c, 34, 34);
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), null, c, 16, 16);
        var arc = new StreamGeometry();
        using (var g = arc.Open())
        {
            g.BeginFigure(new Point(c.X - 96, c.Y - 40), false, false);
            g.ArcTo(new Point(c.X - 30, c.Y - 100), new Size(104, 104), 0, false, SweepDirection.Clockwise, true, false);
        }
        arc.Freeze();
        dc.DrawGeometry(null, Line(9, 0.55), arc);
    }

    private static void Handheld(DrawingContext dc, Brush shadow)
    {
        var body = new Rect(176, 56, 160, 236);
        dc.DrawRoundedRectangle(shadow, null, new Rect(body.X + 6, body.Y + 8, body.Width, body.Height), 22, 22);
        dc.DrawRoundedRectangle(White(0.92), null, body, 22, 22);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), null, new Rect(194, 76, 124, 98), 10, 10);   // the screen
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)), null, new Rect(202, 84, 108, 82), 6, 6);
        var dark = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0));
        dc.DrawRoundedRectangle(dark, null, new Rect(204, 224, 44, 12), 5, 5);                                                  // the direction pad
        dc.DrawRoundedRectangle(dark, null, new Rect(220, 208, 12, 44), 5, 5);
        dc.DrawEllipse(dark, null, new Point(290, 222), 11, 11);                                                                // the buttons
        dc.DrawEllipse(dark, null, new Point(312, 240), 11, 11);
    }

    private static void Stick(DrawingContext dc, Brush shadow)
    {
        var base1 = new Rect(126, 188, 260, 104);
        dc.DrawRoundedRectangle(shadow, null, new Rect(base1.X + 6, base1.Y + 8, base1.Width, base1.Height), 22, 22);
        dc.DrawRoundedRectangle(White(0.92), null, base1, 22, 22);
        dc.DrawLine(Line(16), new Point(196, 238), new Point(196, 130));                                                         // the stick
        dc.DrawEllipse(White(0.97), null, new Point(196, 112), 38, 38);
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(60, 0, 0, 0)), null, new Point(206, 122), 20, 20);
        var dark = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0));
        foreach (var p in new[] { new Point(276, 222), new Point(322, 212), new Point(358, 244), new Point(300, 262) }) dc.DrawEllipse(dark, null, p, 15, 15);
    }

    private static void Pad(DrawingContext dc, Brush shadow)
    {
        var body = new Rect(106, 120, 300, 150);
        dc.DrawRoundedRectangle(shadow, null, new Rect(body.X + 6, body.Y + 8, body.Width, body.Height), 70, 70);
        dc.DrawRoundedRectangle(White(0.92), null, body, 70, 70);
        var dark = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0));
        dc.DrawRoundedRectangle(dark, null, new Rect(156, 188, 52, 14), 5, 5);
        dc.DrawRoundedRectangle(dark, null, new Rect(175, 169, 14, 52), 5, 5);
        dc.DrawEllipse(dark, null, new Point(322, 178), 14, 14);
        dc.DrawEllipse(dark, null, new Point(356, 204), 14, 14);
    }
}
