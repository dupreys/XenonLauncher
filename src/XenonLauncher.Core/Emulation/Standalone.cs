namespace XenonLauncher.Core.Emulation;

/// <summary>A standalone emulator the launcher knows: how to recognise its program, what it runs and how it is told to open a ROM.</summary>
public sealed record StandaloneDef(string Id, string Name, string[] Prefixes, string[] Platforms, string Args);

public static class Standalone
{
    public const string RomToken = "{rom}";

    public static readonly IReadOnlyList<StandaloneDef> All = new StandaloneDef[]
    {
        new("dolphin", "Dolphin", new[] { "dolphin" }, new[] { "gamecube", "wii" }, "-b -e \"{rom}\""),
        new("pcsx2", "PCSX2", new[] { "pcsx2" }, new[] { "ps2" }, "-batch -fullscreen -- \"{rom}\""),
        new("cemu", "Cemu", new[] { "cemu" }, new[] { "wiiu" }, "-f -g \"{rom}\""),
        new("duckstation", "DuckStation", new[] { "duckstation" }, new[] { "ps1" }, "-batch -fullscreen -- \"{rom}\""),
        new("ppsspp", "PPSSPP", new[] { "ppsspp" }, new[] { "psp" }, "\"{rom}\" --fullscreen"),
        new("melonds", "melonDS", new[] { "melonds" }, new[] { "nds" }, "-f \"{rom}\""),
        new("mgba", "mGBA", new[] { "mgba" }, new[] { "gba", "gb" }, "-f \"{rom}\""),
    };

    /// <summary>The arguments the person can step through for a custom emulator (or to replace the default of a known one).</summary>
    public static readonly string[] Presets =
    {
        "\"{rom}\"",
        "-f \"{rom}\"",
        "--fullscreen \"{rom}\"",
        "-fullscreen \"{rom}\"",
        "/f \"{rom}\"",
        "-batch -fullscreen -- \"{rom}\"",
        "-e \"{rom}\"",
    };

    public static StandaloneDef? ById(string? id) => All.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>The known emulator whose program this is (by the file name), or null.</summary>
    public static StandaloneDef? Identify(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        var name = Path.GetFileNameWithoutExtension(exePath).ToLowerInvariant();
        if (name.Contains("tool") || name.Contains("unins")) return null; // DolphinTool, uninstallers
        return All.FirstOrDefault(d => d.Prefixes.Any(name.StartsWith));
    }

    /// <summary>The arguments of an emulator (its own text, else the known default, else just the ROM) with the ROM in place.</summary>
    public static List<string> Arguments(EmulatorEntry emulator, string rom)
    {
        var template = emulator.Args is { Length: > 0 } own ? own : ById(emulator.Profile)?.Args ?? "\"{rom}\"";
        if (!template.Contains(RomToken, StringComparison.Ordinal)) template += " \"" + RomToken + "\"";
        return EsdeInstall.Tokenize(template).Select(t => t.Replace(RomToken, rom, StringComparison.Ordinal)).ToList();
    }
}
