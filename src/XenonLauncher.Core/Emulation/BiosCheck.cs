namespace XenonLauncher.Core.Emulation;

/// <summary>One platform's BIOS check: what the emulator that opens it needs, and whether the files are where it looks.</summary>
public sealed record BiosLine(string Platform, string Emulator, bool Ok, bool Optional, string Detail, string? Folder);

/// <summary>
/// Looks, for each platform that has a ROM folder, whether the BIOS / firmware files its emulator needs are in place. RetroArch looks in its "system" folder
/// (the one in retroarch.cfg, otherwise "system" beside the program); DuckStation and PCSX2 have a "bios" folder. The launcher never downloads BIOS files:
/// it only tells which ones are missing and where they go. The file names are the usual ones; a dump with another name is not recognised.
/// </summary>
public static class BiosCheck
{
    private sealed record Need(string Description, string[] AnyOf, bool Optional = false);

    // RetroArch: platform -> cores that need it (null: any core) -> the files (one of each group is enough)
    private static readonly (string Platform, string[]? Cores, Need[] Needs)[] RetroArchNeeds =
    {
        ("ps1", new[] { "swanstation", "duckstation", "mednafen_psx_hw", "mednafen_psx" }, new[] { new Need("BIOS do PlayStation", new[] { "scph5501.bin", "scph5500.bin", "scph5502.bin", "scph1001.bin", "scph7001.bin", "scph101.bin" }) }),
        ("ps1", new[] { "pcsx_rearmed" }, new[] { new Need("BIOS do PlayStation (sem ela roda com uma versão embutida, mais fraca)", new[] { "scph5501.bin", "scph5500.bin", "scph5502.bin", "scph1001.bin", "scph7001.bin", "scph101.bin" }, true) }),
        ("saturn", null, new[] { new Need("BIOS do Saturn", new[] { "sega_101.bin", "mpr-17933.bin", "saturn_bios.bin" }) }),
        ("dreamcast", null, new[] { new Need("BIOS do Dreamcast (dc_boot.bin)", new[] { "dc/dc_boot.bin", "dc_boot.bin" }), new Need("Memória do Dreamcast (dc_flash.bin)", new[] { "dc/dc_flash.bin", "dc_flash.bin" }) }),
        ("nds", new[] { "melonds", "melondsds" }, new[] { new Need("BIOS do ARM7 (bios7.bin)", new[] { "bios7.bin", "melonDS DS/bios7.bin", "melonDS/bios7.bin" }), new Need("BIOS do ARM9 (bios9.bin)", new[] { "bios9.bin", "melonDS DS/bios9.bin", "melonDS/bios9.bin" }), new Need("Firmware (firmware.bin)", new[] { "firmware.bin", "melonDS DS/firmware.bin", "melonDS/firmware.bin" }, true) }),
        ("segacd", null, new[] { new Need("BIOS do Mega CD (bios_CD_U.bin, bios_CD_E.bin ou bios_CD_J.bin)", new[] { "bios_CD_U.bin", "bios_CD_E.bin", "bios_CD_J.bin" }) }),
        ("pcengine", null, new[] { new Need("BIOS do PC Engine CD (syscard3.pce), só para jogos em CD", new[] { "syscard3.pce", "syscard3.bin" }, true) }),
        ("gba", null, new[] { new Need("BIOS do Game Boy Advance (gba_bios.bin), opcional", new[] { "gba_bios.bin" }, true) }),
        ("lynx", new[] { "handy" }, new[] { new Need("BIOS do Lynx (lynxboot.img)", new[] { "lynxboot.img" }) }),
        ("nes", null, new[] { new Need("BIOS do Famicom Disk System (disksys.rom), só para jogos de disco", new[] { "disksys.rom" }, true) }),
    };

    public static List<BiosLine> Check(IEnumerable<RomFolder> folders, IReadOnlyList<EmulatorEntry> emulators)
    {
        var lines = new List<BiosLine>();
        foreach (var folder in folders)
        {
            var platform = Platforms.Find(folder.Platform);
            if (platform is null || EmulatorProvider.Resolve(folder, emulators) is not { } found) continue;
            var (emulator, core) = found;
            if (emulator.Kind == "RetroArch")
            {
                var system = SystemFolder(emulator.ExePath);
                var needs = RetroArchNeeds.Where(n => n.Platform == platform.Key && (n.Cores is null || (core is not null && n.Cores.Contains(core, StringComparer.OrdinalIgnoreCase)))).SelectMany(n => n.Needs).ToList();
                if (needs.Count == 0) continue;
                var missing = needs.Where(n => !n.AnyOf.Any(f => File.Exists(Path.Combine(system, f.Replace('/', Path.DirectorySeparatorChar))))).ToList();
                var required = missing.Where(m => !m.Optional).ToList();
                lines.Add(new BiosLine(platform.Name, "RetroArch" + (core is null ? "" : " · " + core), required.Count == 0 && missing.Count == 0, required.Count == 0 && missing.Count > 0,
                    missing.Count == 0 ? "Tudo no lugar." : "Faltam: " + string.Join("; ", missing.Select(m => m.Description)) + ". Coloque na pasta system do RetroArch.", system));
            }
            else if (emulator.Kind == "Standalone" && (Standalone.Identify(emulator.ExePath)?.Id ?? emulator.Profile)?.ToLowerInvariant() is "duckstation" or "pcsx2")
            {
                var id = (Standalone.Identify(emulator.ExePath)?.Id ?? emulator.Profile)!.ToLowerInvariant();
                var name = id == "pcsx2" ? "PCSX2" : "DuckStation";
                var dir = Path.GetDirectoryName(emulator.ExePath) ?? "";
                var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                var options = new[] { Path.Combine(dir, "bios"), Path.Combine(docs, name, "bios") };
                var has = options.Any(HasBin);
                lines.Add(new BiosLine(platform.Name, name, has, false, has ? "Tudo no lugar." : $"Falta a BIOS do {(id == "pcsx2" ? "PlayStation 2" : "PlayStation")} (um arquivo .bin). Coloque na pasta bios do {name}.", options.FirstOrDefault(Directory.Exists) ?? options[1]));
            }
        }
        return lines;
    }

    private static bool HasBin(string folder)
    {
        try { return Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*.bin").Any(f => new FileInfo(f).Length > 100 * 1024); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>The "system" folder of a RetroArch: the one in its retroarch.cfg, otherwise "system" beside the program.</summary>
    public static string SystemFolder(string exePath)
    {
        var dir = Path.GetDirectoryName(exePath) ?? "";
        var fallback = Path.Combine(dir, "system");
        try
        {
            var cfg = RetroArchAccount.ConfigPath(exePath);
            if (cfg is null || !File.Exists(cfg)) return fallback;
            foreach (var line in File.ReadLines(cfg))
            {
                var eq = line.IndexOf('=');
                if (eq <= 0 || line[..eq].Trim() != "system_directory") continue;
                var value = line[(eq + 1)..].Trim().Trim('"');
                if (value.Length == 0 || value == "default") return fallback;
                if (value.StartsWith(":", StringComparison.Ordinal)) return Path.Combine(dir, value.TrimStart(':', '\\', '/'));
                return value;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return fallback;
    }
}
