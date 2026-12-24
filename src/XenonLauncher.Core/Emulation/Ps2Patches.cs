using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace XenonLauncher.Core.Emulation;

/// <summary>
/// Widescreen 16:9 and 60 FPS of ONE PS2 game in PCSX2. The game is identified like PCSX2 does (serial from SYSTEM.CNF + the CRC of the boot ELF),
/// the patches come from PCSX2's own patches.zip (or .pnach files in its "patches" folder), and each choice is written to that game's
/// gamesettings\SERIAL_CRC.ini under [Patches] (Enable = name / Disable = name). Works with plain .iso discs.
/// </summary>
public static class Ps2Patches
{
    public sealed record Info(string Serial, uint Crc, string Root, string Stem, string? Widescreen, string? Fps)
    {
        public bool Any => Widescreen is not null || Fps is not null;
    }

    public static Info? Find(string? rom, string? exePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(rom) || string.IsNullOrWhiteSpace(exePath) || !File.Exists(rom)) return null;
            if (!string.Equals(Standalone.Identify(exePath)?.Id, "pcsx2", StringComparison.OrdinalIgnoreCase)) return null;
            if (!rom.EndsWith(".iso", StringComparison.OrdinalIgnoreCase)) return null;
            var root = Root(exePath);
            if (root is null) return null;
            var id = Identify(rom);
            if (id is null) return null;
            var stem = $"{id.Value.Serial}_{id.Value.Crc:X8}";
            var names = PatchNames(exePath, root, stem, id.Value.Crc);
            var ws = names.FirstOrDefault(n => n.Equals("Widescreen 16:9", StringComparison.OrdinalIgnoreCase));
            var fps = names.FirstOrDefault(n => n.StartsWith("60 FPS", StringComparison.OrdinalIgnoreCase));
            return new Info(id.Value.Serial, id.Value.Crc, root, stem, ws, fps);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException) { return null; }
    }

    /// <summary>
    /// PCSX2 reads its game patches from resources\patches.zip. When it is missing or older than 30 days, the newest one is taken from PCSX2's own
    /// patches repository on GitHub (checked as a zip before it replaces the old one). Returns true when a new file was saved.
    /// </summary>
    public static async Task<bool> EnsureZipAsync(string? exePath, HttpClient web, CancellationToken ct)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(exePath) || !string.Equals(Standalone.Identify(exePath)?.Id, "pcsx2", StringComparison.OrdinalIgnoreCase)) return false;
            var folder = Path.Combine(Path.GetDirectoryName(exePath) ?? "", "resources");
            var target = Path.Combine(folder, "patches.zip");
            if (File.Exists(target) && DateTime.UtcNow - File.GetLastWriteTimeUtc(target) < TimeSpan.FromDays(30)) return false;
            if (System.Diagnostics.Process.GetProcesses().Any(p => p.ProcessName.StartsWith("pcsx2", StringComparison.OrdinalIgnoreCase))) return false;
            Directory.CreateDirectory(folder);
            var bytes = await web.GetByteArrayAsync("https://github.com/PCSX2/pcsx2_patches/releases/latest/download/patches.zip", ct);
            if (bytes.Length < 1000 || bytes.Length > 60_000_000) return false;
            var temp = target + ".xenon";
            await File.WriteAllBytesAsync(temp, bytes, ct);
            using (var check = ZipFile.OpenRead(temp)) if (check.Entries.Count == 0) { File.Delete(temp); return false; }
            if (File.Exists(target)) File.Copy(target, target + ".previous", true);
            File.Move(temp, target, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or InvalidDataException or TaskCanceledException) { return false; }
    }

    /// <summary>The folder that holds inis\PCSX2.ini (beside the program when portable, else Documents\PCSX2).</summary>
    private static string? Root(string exe)
    {
        var dir = Path.GetDirectoryName(exe) ?? "";
        var docs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PCSX2");
        foreach (var root in new[] { dir, docs })
            if (File.Exists(Path.Combine(root, "inis", "PCSX2.ini"))) return root;
        return null;
    }

    private static string GameFile(Info info) => Path.Combine(info.Root, "gamesettings", info.Stem + ".ini");

    private static List<string> PatchNames(string exe, string root, string stem, uint crc)
    {
        var names = new List<string>();
        var wanted = new[] { stem + ".pnach", crc.ToString("X8") + ".pnach" };
        foreach (var folder in new[] { Path.Combine(root, "patches") })
            foreach (var w in wanted)
            {
                var file = Path.Combine(folder, w);
                if (File.Exists(file)) names.AddRange(Groups(File.ReadAllText(file)));
            }
        foreach (var zip in new[] { Path.Combine(root, "resources", "patches.zip"), Path.Combine(Path.GetDirectoryName(exe) ?? "", "resources", "patches.zip") }.Distinct())
        {
            if (!File.Exists(zip)) continue;
            using var archive = ZipFile.OpenRead(zip);
            foreach (var w in wanted)
            {
                var entry = archive.GetEntry(w);
                if (entry is null || entry.Length > 4_000_000) continue;
                using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
                names.AddRange(Groups(reader.ReadToEnd()));
                break;
            }
            if (names.Count > 0) break;
        }
        return names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The names of the [groups] of a .pnach that hold at least one patch= line.</summary>
    private static IEnumerable<string> Groups(string text)
    {
        string? current = null;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']')) { current = line[1..^1].Trim(); continue; }
            if (current is { Length: > 0 and <= 200 } && line.StartsWith("patch", StringComparison.OrdinalIgnoreCase) && line.Contains('=') && seen.Add(current))
                yield return current;
        }
    }

    public static bool IsOn(Info info, string name, bool widescreen)
    {
        var lines = File.Exists(GameFile(info)) ? File.ReadAllLines(GameFile(info)) : Array.Empty<string>();
        var enabled = Listed(lines, "Enable", name);
        var disabled = Listed(lines, "Disable", name);
        if (disabled) return false;
        if (enabled) return true;
        if (!widescreen) return false;
        // widescreen can also come from the global switch of PCSX2
        var main = Path.Combine(info.Root, "inis", "PCSX2.ini");
        var global = File.Exists(main) ? EmulatorAccounts.Get(File.ReadAllLines(main), "EmuCore", "EnableWideScreenPatches") : null;
        return string.Equals(global?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
    }

    private static bool Listed(IEnumerable<string> lines, string key, string name)
    {
        var inside = false;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']')) { inside = line[1..^1].Equals("Patches", StringComparison.OrdinalIgnoreCase); continue; }
            if (!inside) continue;
            var eq = line.IndexOf('=');
            if (eq > 0 && line[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase) && line[(eq + 1)..].Trim() == name) return true;
        }
        return false;
    }

    /// <summary>Turns one patch on or off for this game. Returns the new state, or null when it could not be written (PCSX2 open, no access).</summary>
    public static bool? Toggle(Info info, string name, bool widescreen)
    {
        try
        {
            if (System.Diagnostics.Process.GetProcesses().Any(p => p.ProcessName.StartsWith("pcsx2", StringComparison.OrdinalIgnoreCase))) return null;
            var now = IsOn(info, name, widescreen);
            var path = GameFile(info);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>();
            // take this patch out of both lists, then add it to the one that says what is wanted
            var at = lines.FindIndex(l => l.Trim().Equals("[Patches]", StringComparison.OrdinalIgnoreCase));
            if (at < 0) { if (lines.Count > 0 && lines[^1].Trim().Length > 0) lines.Add(""); lines.Add("[Patches]"); at = lines.Count - 1; }
            var end = at + 1;
            while (end < lines.Count && !lines[end].TrimStart().StartsWith('[')) end++;
            for (var i = end - 1; i > at; i--)
            {
                var eq = lines[i].IndexOf('=');
                if (eq <= 0) continue;
                var key = lines[i][..eq].Trim();
                if ((key.Equals("Enable", StringComparison.OrdinalIgnoreCase) || key.Equals("Disable", StringComparison.OrdinalIgnoreCase)) && lines[i][(eq + 1)..].Trim() == name)
                { lines.RemoveAt(i); end--; }
            }
            lines.Insert(end, (now ? "Disable = " : "Enable = ") + name);
            var temp = path + ".xenon";
            File.WriteAllLines(temp, lines, new UTF8Encoding(false));
            File.Move(temp, path, true);
            return !now;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    // ---- Disc: serial and CRC ----------------------------------------------------------------------------------------

    private static (string Serial, uint Crc)? Identify(string iso)
    {
        using var fs = IsoReader.Open(iso);
        if (fs is null) return null;
        var cnf = fs.ReadFile("SYSTEM.CNF");
        if (cnf is null) return null;
        var m = Regex.Match(Encoding.ASCII.GetString(cnf), @"BOOT2\s*=\s*cdrom0?:\\?([^\r\n;]+)", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        var path = m.Groups[1].Value.Trim().Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (path.Length == 0) return null;
        var sm = Regex.Match(path[^1], @"^([A-Z]{4})_(\d{3})\.(\d{2})$", RegexOptions.IgnoreCase);
        if (!sm.Success) return null;
        var serial = $"{sm.Groups[1].Value.ToUpperInvariant()}-{sm.Groups[2].Value}{sm.Groups[3].Value}";
        var elf = fs.ReadFile(path);
        if (elf is null || elf.Length < 52 || elf[0] != 0x7F || elf[1] != (byte)'E') return null;
        uint crc = 0;
        for (var i = 0; i + 4 <= elf.Length; i += 4) crc ^= BitConverter.ToUInt32(elf, i);
        return crc == 0 ? null : (serial, crc);
    }
}
