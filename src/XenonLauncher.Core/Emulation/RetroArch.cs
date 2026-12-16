namespace XenonLauncher.Core.Emulation;

/// <summary>What the launcher knows about a RetroArch installation: its cores, and the command that opens a ROM with one of them.</summary>
public static class RetroArch
{
    public static bool IsRetroArch(string? exePath) =>
        !string.IsNullOrWhiteSpace(exePath) && Path.GetFileName(exePath).StartsWith("retroarch", StringComparison.OrdinalIgnoreCase)
        && exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>The cores folder: "cores" beside retroarch.exe (a portable install, the usual one on Windows).</summary>
    public static string CoresFolder(string exePath) => Path.Combine(Path.GetDirectoryName(exePath) ?? "", "cores");

    /// <summary>Installed core names, without the "_libretro.dll" ("snes9x", "mgba").</summary>
    public static List<string> InstalledCores(string exePath)
    {
        var dir = CoresFolder(exePath);
        var list = new List<string>();
        try
        {
            if (Directory.Exists(dir))
                foreach (var file in Directory.EnumerateFiles(dir, "*_libretro.dll"))
                    list.Add(Path.GetFileName(file)[..^"_libretro.dll".Length]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    /// <summary>The cores that can run the platform and are installed, best first.</summary>
    public static List<string> CoresFor(Platform platform, IReadOnlyCollection<string> installed) =>
        platform.Cores.Where(c => installed.Contains(c, StringComparer.OrdinalIgnoreCase)).Select(c => installed.First(i => i.Equals(c, StringComparison.OrdinalIgnoreCase))).ToList();

    public static string CoreFile(string exePath, string core) => Path.Combine(CoresFolder(exePath), core + "_libretro.dll");

    /// <summary>The program arguments: full screen, the core and the ROM (the game's own launch options are added by the caller).</summary>
    public static List<string> Arguments(string exePath, string core, string rom) => new() { "-f", "-L", CoreFile(exePath, core), rom };
}
