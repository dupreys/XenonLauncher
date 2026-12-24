using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace XenonLauncher.Core.Emulation;

/// <summary>One per-game choice the launcher can change: a title, the current value and a step to the next one (null when it could not be saved).</summary>
public sealed class GameTweak
{
    public required string Title { get; init; }
    public required Func<string> Value { get; init; }
    public required Func<bool> Step { get; init; }
}

/// <summary>Per-game improvements written to the emulator's own per-game files: DuckStation patches (widescreen...) and PPSSPP's internal resolution.</summary>
public static class GameTweaks
{
    private static bool Running(string prefix) =>
        System.Diagnostics.Process.GetProcesses().Any(p => p.ProcessName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    /// <summary>The choices that exist for this game ("duckstation" with a PS1 disc image, "ppsspp" with a PSP .iso); empty when none applies.</summary>
    public static List<GameTweak> For(string? platform, string? rom, string? exePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(rom) || string.IsNullOrWhiteSpace(exePath) || !File.Exists(rom)) return new();
            return Standalone.Identify(exePath)?.Id switch
            {
                "duckstation" when platform == "ps1" => DuckStation(rom, exePath),
                "ppsspp" when platform == "psp" => Ppsspp(rom, exePath),
                _ => new(),
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException) { return new(); }
    }

    // ---- DuckStation ---------------------------------------------------------------------------------------------------

    private sealed record Cht(string Name, string? Aspect);

    private static List<GameTweak> DuckStation(string rom, string exe)
    {
        var tweaks = new List<GameTweak>();
        var image = DiscImage(rom);
        if (image is null) return tweaks;
        string? serial;
        using (var iso = IsoReader.Open(image))
        {
            var cnf = iso?.ReadFile("SYSTEM.CNF");
            if (cnf is null) return tweaks;
            var m = Regex.Match(Encoding.ASCII.GetString(cnf), @"BOOT\s*=\s*cdrom:\\?(?:[^\r\n;]*\\)?([A-Z]{4})_(\d{3})\.(\d{2})", RegexOptions.IgnoreCase);
            if (!m.Success) return tweaks;
            serial = $"{m.Groups[1].Value.ToUpperInvariant()}-{m.Groups[2].Value}{m.Groups[3].Value}";
        }
        var ini = EmulatorAccounts.IniPaths("duckstation", exe).FirstOrDefault();
        if (ini is null) return tweaks;
        var root = Path.GetDirectoryName(ini)!;
        var codes = DuckCodes(root, serial);
        if (codes.Count == 0) return tweaks;
        var game = Path.Combine(root, "gamesettings", serial + ".ini");
        foreach (var code in codes)
        {
            var c = code;
            tweaks.Add(new GameTweak
            {
                Title = c.Name,
                Value = () => PatchIni.Listed(game, "Enable", c.Name) ? "ligado" : "desligado",
                Step = () =>
                {
                    if (Running("duckstation")) return false;
                    var on = !PatchIni.Listed(game, "Enable", c.Name);
                    // only one fixed-aspect patch at a time
                    if (on && c.Aspect is not null)
                        foreach (var other in codes.Where(o => o.Aspect is not null && o.Name != c.Name)) PatchIni.Set(game, other.Name, false, false);
                    return PatchIni.Set(game, c.Name, on, false);
                },
            });
        }
        return tweaks;
    }

    /// <summary>The .bin/.iso that holds the disc's files (a .cue points to it). a .chd is read by ChdStream; PBP is not.</summary>
    private static string? DiscImage(string rom)
    {
        var ext = Path.GetExtension(rom).ToLowerInvariant();
        if (ext is ".iso" or ".bin" or ".img" or ".chd") return rom;
        if (ext != ".cue") return null;
        var m = Regex.Match(File.ReadAllText(rom), "FILE\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        var file = Path.Combine(Path.GetDirectoryName(rom) ?? "", m.Groups[1].Value);
        return File.Exists(file) ? file : null;
    }

    private static List<Cht> DuckCodes(string root, string serial)
    {
        var text = "";
        var zip = Path.Combine(root, "resources", "patches.zip");
        if (File.Exists(zip))
        {
            using var archive = ZipFile.OpenRead(zip);
            if (archive.Entries.Any(e => e.Name.StartsWith(serial + "_", StringComparison.OrdinalIgnoreCase))) return new(); // a revision-specific file: not guessed
            if (archive.GetEntry(serial + ".cht") is { Length: < 2_000_000 } entry)
            {
                using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
                text = reader.ReadToEnd();
            }
        }
        var list = new List<Cht>();
        string? name = null, aspect = null;
        var option = false; var manual = false; var body = false;
        void Flush()
        {
            if (name is { Length: > 0 and <= 200 } && body && !option && !manual) list.Add(new Cht(name, aspect));
            name = null; aspect = null; option = false; manual = false; body = false;
        }
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']')) { Flush(); name = line[1..^1].Trim(); continue; }
            if (line.Length == 0 || line[0] is '#' or ';') continue;
            var eq = line.IndexOf('=');
            if (eq > 0 && !char.IsDigit(line[0]))
            {
                var key = line[..eq].Trim(); var value = line[(eq + 1)..].Trim();
                if (key == "Activation") manual = value is not ("EndFrame" or "StartFrame");
                else if (key == "OverrideAspectRatio") aspect = value;
                else if (key.StartsWith("Option", StringComparison.Ordinal)) option = true;
            }
            else body = true;
        }
        Flush();
        return list.GroupBy(c => c.Name).Where(g => g.Count() == 1).Select(g => g.First()).ToList();
    }

    // ---- PPSSPP -------------------------------------------------------------------------------------------------------

    private static readonly int[] Scales = { 0, 2, 3, 4, 5, 8, 10 }; // 0: what PPSSPP has chosen for all games

    private static List<GameTweak> Ppsspp(string rom, string exe)
    {
        var tweaks = new List<GameTweak>();
        if (!rom.EndsWith(".iso", StringComparison.OrdinalIgnoreCase)) return tweaks;
        string? id;
        using (var iso = IsoReader.Open(rom)) id = DiscId(iso?.ReadFile("PSP_GAME", "PARAM.SFO"));
        if (id is null) return tweaks;
        var dir = Path.GetDirectoryName(exe) ?? "";
        var docs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PPSSPP");
        var memstick = new[] { Path.Combine(dir, "memstick"), docs }.FirstOrDefault(Directory.Exists);
        if (memstick is null) return tweaks;
        var file = Path.Combine(memstick, "PSP", "SYSTEM", id + "_ppsspp.ini");
        tweaks.Add(new GameTweak
        {
            Title = "Resolução interna",
            Value = () => { var v = PatchIni.Value(file, "Graphics", "InternalResolution"); return int.TryParse(v, out var n) && n > 0 ? n + "x" : "Padrão"; },
            Step = () =>
            {
                if (Running("ppsspp")) return false;
                var now = int.TryParse(PatchIni.Value(file, "Graphics", "InternalResolution"), out var n) ? n : 0;
                var at = Array.IndexOf(Scales, now);
                var next = Scales[(at + 1) % Scales.Length]; // an unknown value goes back to the first
                return PatchIni.SetValue(file, "Graphics", "InternalResolution", next == 0 ? null : next.ToString());
            },
        });
        return tweaks;
    }

    private static string? DiscId(byte[]? sfo)
    {
        if (sfo is null || sfo.Length < 20 || sfo[0] != 0 || sfo[1] != (byte)'P' || sfo[2] != (byte)'S' || sfo[3] != (byte)'F') return null;
        var keys = BitConverter.ToInt32(sfo, 8); var data = BitConverter.ToInt32(sfo, 12); var count = BitConverter.ToInt32(sfo, 16);
        for (var i = 0; i < count && 20 + (i + 1) * 16 <= sfo.Length; i++)
        {
            var e = 20 + i * 16;
            var ko = keys + BitConverter.ToUInt16(sfo, e);
            var end = Array.IndexOf(sfo, (byte)0, ko);
            if (ko < 0 || end < 0 || Encoding.ASCII.GetString(sfo, ko, end - ko) != "DISC_ID") continue;
            var at = data + BitConverter.ToInt32(sfo, e + 12); var len = BitConverter.ToInt32(sfo, e + 4);
            if (at < 0 || len <= 0 || at + len > sfo.Length) return null;
            var id = Encoding.ASCII.GetString(sfo, at, len).TrimEnd('\0').Trim().ToUpperInvariant();
            return Regex.IsMatch(id, "^[A-Z]{4}\\d{5}$") ? id : null;
        }
        return null;
    }
}

/// <summary>Small helpers to read and change an .ini file without disturbing the rest of it.</summary>
internal static class PatchIni
{
    public static string? Value(string path, string section, string key)
        => File.Exists(path) ? EmulatorAccounts.Get(File.ReadAllLines(path), section, key)?.Trim() : null;

    public static bool Listed(string path, string key, string name)
    {
        if (!File.Exists(path)) return false;
        var inside = false;
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']')) { inside = line[1..^1].Equals("Patches", StringComparison.OrdinalIgnoreCase); continue; }
            var eq = line.IndexOf('=');
            if (inside && eq > 0 && line[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase) && line[(eq + 1)..].Trim() == name) return true;
        }
        return false;
    }

    /// <summary>Adds (on) or takes out (off) "Enable = name" in [Patches] of a per-game file.</summary>
    public static bool Set(string path, string name, bool on, bool writeDisable)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>();
            var at = lines.FindIndex(l => l.Trim().Equals("[Patches]", StringComparison.OrdinalIgnoreCase));
            if (at < 0)
            {
                if (!on) return true;
                if (lines.Count > 0 && lines[^1].Trim().Length > 0) lines.Add("");
                lines.Add("[Patches]"); at = lines.Count - 1;
            }
            var end = at + 1;
            while (end < lines.Count && !lines[end].TrimStart().StartsWith('[')) end++;
            for (var i = end - 1; i > at; i--)
            {
                var eq = lines[i].IndexOf('=');
                if (eq > 0 && lines[i][..eq].Trim().Equals("Enable", StringComparison.OrdinalIgnoreCase) && lines[i][(eq + 1)..].Trim() == name) { lines.RemoveAt(i); end--; }
            }
            if (on) lines.Insert(end, "Enable = " + name);
            Write(path, lines);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Sets key = value in a section (created when missing); a null value removes the line.</summary>
    public static bool SetValue(string path, string section, string key, string? value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>();
            var at = lines.FindIndex(l => l.Trim().Equals("[" + section + "]", StringComparison.OrdinalIgnoreCase));
            if (at < 0)
            {
                if (value is null) return true;
                if (lines.Count > 0 && lines[^1].Trim().Length > 0) lines.Add("");
                lines.Add("[" + section + "]"); at = lines.Count - 1;
            }
            var end = at + 1;
            while (end < lines.Count && !lines[end].TrimStart().StartsWith('[')) end++;
            var found = false;
            for (var i = end - 1; i > at; i--)
            {
                var eq = lines[i].IndexOf('=');
                if (eq <= 0 || !lines[i][..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
                if (value is null) { lines.RemoveAt(i); end--; }
                else if (!found) { lines[i] = key + " = " + value; found = true; }
            }
            if (value is not null && !found) lines.Insert(end, key + " = " + value);
            Write(path, lines);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private static void Write(string path, List<string> lines)
    {
        var temp = path + ".xenon";
        File.WriteAllLines(temp, lines, new UTF8Encoding(false));
        File.Move(temp, path, true);
    }
}
