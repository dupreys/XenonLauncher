using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace XenonLauncher.App;

/// <summary>The highlight colour of the interface (Settings > Aparência). "Blue" is the original look.</summary>
internal static class AccentTheme
{
    /// <summary>key, name shown, main colour, light colour (gradient start), partner colour (gradient end).</summary>
    public static readonly (string Key, string Name, string Main, string Light, string Partner)[] Choices =
    {
        ("Blue",   "Azul",     "#7FD0FF", "#9BE3FF", "#A78BFA"),
        ("Green",  "Verde",    "#6EE7A0", "#A6F3C4", "#7FD0FF"),
        ("Purple", "Roxo",     "#B794FF", "#D0B8FF", "#FF8AD8"),
        ("Pink",   "Rosa",     "#FF7FB0", "#FFA8CB", "#FFB27F"),
        ("Orange", "Laranja",  "#FFA94D", "#FFC884", "#FF7F7F"),
        ("Red",    "Vermelho", "#FF6B6B", "#FF9A9A", "#FFA94D"),
        ("Yellow", "Amarelo",  "#FFD84D", "#FFE88A", "#FFA94D"),
        ("White",  "Branco",   "#E6EAF0", "#FFFFFF", "#9AA4B5"),
    };

    public static (string Key, string Name, string Main, string Light, string Partner) Of(string key) =>
        Choices.FirstOrDefault(c => c.Key == key) is { Key: not null } found ? found : Choices[0];

    public static string Next(string key)
    {
        var at = Array.FindIndex(Choices, c => c.Key == key);
        return Choices[(at + 1) % Choices.Length].Key;
    }

    private static Color C(string hex, byte? alpha = null)
    {
        var c = (Color)ColorConverter.ConvertFromString(hex);
        return alpha is { } a ? Color.FromArgb(a, c.R, c.G, c.B) : c;
    }

    /// <summary>Paints the shared resources with the chosen colour. Everything that points at them updates at once.</summary>
    public static void Apply(string key)
    {
        var res = Application.Current.Resources;
        var p = Of(key);
        var main = C(p.Main);
        Set(res, "AccentBrush", main);
        Set(res, "AccentEdge", C(p.Main, 0x80));
        Set(res, "AccentLine", C(p.Main, 0x2A));
        if (res["AccentGrad"] is LinearGradientBrush grad && grad.GradientStops.Count >= 3 && !grad.IsFrozen)
        {
            grad.GradientStops[0].Color = C(p.Light);
            grad.GradientStops[1].Color = main;
            grad.GradientStops[2].Color = C(p.Partner);
        }
        else res["AccentGrad"] = new LinearGradientBrush(new GradientStopCollection { new(C(p.Light), 0), new(main, 0.55), new(C(p.Partner), 1) }, new Point(0, 0), new Point(1, 1));
        if (res["AccentSoft"] is LinearGradientBrush soft && soft.GradientStops.Count >= 2 && !soft.IsFrozen)
        {
            soft.GradientStops[0].Color = C(p.Main, 0x38);
            soft.GradientStops[1].Color = C(p.Partner, 0x33);
        }
        foreach (var name in new[] { "Glow", "GlowSoft" })
            if (res[name] is DropShadowEffect fx && !fx.IsFrozen) fx.Color = main;
    }

    private static void Set(ResourceDictionary res, string name, Color color)
    {
        if (res[name] is SolidColorBrush brush && !brush.IsFrozen) brush.Color = color;
        else res[name] = new SolidColorBrush(color);
    }
}
