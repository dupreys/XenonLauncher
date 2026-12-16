using System.Text.RegularExpressions;

namespace XenonLauncher.Core.Emulation;

/// <summary>A game platform: what its ROM files look like and which RetroArch cores can run it (best first).</summary>
public sealed record Platform(string Key, string Name, string Short, string[] Extensions, string[] Cores);

public static class Platforms
{

    private static string[] Ext(params string[] e) => e;

    public static readonly IReadOnlyList<Platform> All = new Platform[]
    {
        new("nes", "Nintendo (NES)", "NES", Ext(".nes", ".fds", ".unf", ".unif", ".zip", ".7z"), new[] { "mesen", "nestopia", "fceumm", "quicknes" }),
        new("snes", "Super Nintendo (SNES)", "SNES", Ext(".sfc", ".smc", ".swc", ".fig", ".bs", ".zip", ".7z"), new[] { "snes9x", "bsnes", "mesen-s", "bsnes_hd_beta" }),
        new("gb", "Game Boy / Game Boy Color", "GB", Ext(".gb", ".gbc", ".zip", ".7z"), new[] { "gambatte", "sameboy", "mgba", "gearboy" }),
        new("gba", "Game Boy Advance", "GBA", Ext(".gba", ".zip", ".7z"), new[] { "mgba", "vba_next", "gpsp", "vbam" }),
        new("nds", "Nintendo DS", "NDS", Ext(".nds", ".zip", ".7z"), new[] { "melonds", "desmume", "melondsds" }),
        new("gamecube", "Nintendo GameCube", "GC", Ext(".iso", ".gcm", ".gcz", ".rvz", ".ciso", ".m3u", ".dol", ".zip", ".7z"), new[] { "dolphin" }),
        new("wii", "Nintendo Wii", "WII", Ext(".iso", ".wbfs", ".rvz", ".gcz", ".ciso", ".wad", ".m3u", ".zip", ".7z"), new[] { "dolphin" }),
        new("wiiu", "Nintendo Wii U", "WIIU", Ext(".wua", ".wud", ".wux", ".rpx"), Array.Empty<string>()),
        new("n64", "Nintendo 64", "N64", Ext(".n64", ".z64", ".v64", ".zip", ".7z"), new[] { "mupen64plus_next", "parallel_n64" }),
        new("mastersystem", "Master System / Game Gear", "SMS", Ext(".sms", ".gg", ".zip", ".7z"), new[] { "genesis_plus_gx", "picodrive", "smsplus", "gearsystem" }),
        new("megadrive", "Mega Drive / Genesis", "MD", Ext(".md", ".gen", ".smd", ".bin", ".zip", ".7z"), new[] { "genesis_plus_gx", "picodrive", "blastem" }),
        new("segacd", "Mega CD / Sega CD", "MCD", Ext(".cue", ".chd", ".iso", ".m3u"), new[] { "genesis_plus_gx", "picodrive" }),
        new("saturn", "Sega Saturn", "SAT", Ext(".cue", ".chd", ".iso", ".m3u"), new[] { "mednafen_saturn", "kronos", "yabasanshiro", "yabause" }),
        new("dreamcast", "Sega Dreamcast", "DC", Ext(".gdi", ".cdi", ".chd", ".cue", ".m3u"), new[] { "flycast" }),
        new("ps1", "PlayStation", "PS1", Ext(".cue", ".chd", ".pbp", ".iso", ".m3u", ".ccd"), new[] { "swanstation", "duckstation", "pcsx_rearmed", "mednafen_psx_hw", "mednafen_psx" }),
        new("ps2", "PlayStation 2", "PS2", Ext(".iso", ".chd", ".cso", ".bin", ".gz", ".cue", ".elf", ".m3u"), new[] { "pcsx2", "play" }),
        new("psp", "PlayStation Portable", "PSP", Ext(".iso", ".cso", ".pbp", ".chd"), new[] { "ppsspp" }),
        new("atari2600", "Atari 2600", "2600", Ext(".a26", ".bin", ".zip", ".7z"), new[] { "stella", "stella2014" }),
        new("pcengine", "PC Engine / TurboGrafx-16", "PCE", Ext(".pce", ".sgx", ".cue", ".chd", ".zip", ".7z"), new[] { "mednafen_pce_fast", "mednafen_pce", "geargrafx" }),
        new("lynx", "Atari Lynx", "LYNX", Ext(".lnx", ".zip", ".7z"), new[] { "handy", "mednafen_lynx" }),
        new("neogeo", "Neo Geo", "NEO", Ext(".zip", ".7z"), new[] { "fbneo", "mame" }),
        new("arcade", "Arcade (MAME / FBNeo)", "ARC", Ext(".zip", ".7z"), new[] { "fbneo", "mame", "mame2003_plus" }),
    };

    public static Platform? Find(string? key) => All.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));

    private static readonly Regex Tags = new(@"\s*[\(\[][^\)\]]*[\)\]]", RegexOptions.Compiled);
    private static readonly Regex Article = new(@"^(?<name>.+?),\s*(?<art>The|A|An)(?<rest>\s*[-:].*)?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>The title of a ROM from its file name: "Super Mario World (USA) [!].sfc" becomes "Super Mario World".</summary>
    public static string TitleFromFile(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path).Replace('_', ' ');
        name = Tags.Replace(name, "").Trim();
        var m = Article.Match(name);
        if (m.Success) name = $"{m.Groups["art"].Value} {m.Groups["name"].Value}{m.Groups["rest"].Value}".Trim();
        name = Regex.Replace(name, @"\s{2,}", " ").Trim(' ', '-', '.');
        return name.Length == 0 ? Path.GetFileNameWithoutExtension(path) : name;
    }

    /// <summary>The ROMs of one platform folder (two levels deep, a game per folder is common for discs), one entry per game.</summary>
    public static List<string> FindRoms(Platform platform, string folder, int limit = 5000) => FindRoms(platform.Extensions, folder, limit);

    /// <summary>The same, for any list of extensions (the first ones win when a game exists in two formats).</summary>
    public static List<string> FindRoms(IReadOnlyList<string> extensions, string folder, int limit = 5000)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return result;
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
        var priority = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < extensions.Count; i++) priority.TryAdd(extensions[i], i);
        var files = new List<string>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*", options))
            {
                if (priority.ContainsKey(Path.GetExtension(file))) files.Add(file);
                if (files.Count >= limit * 2) break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        // a playlist (.m3u) stands for all the discs it lists: those discs are not games of their own
        var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m3u in files.Where(f => f.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                var dir = Path.GetDirectoryName(m3u)!;
                foreach (var line in File.ReadAllLines(m3u))
                {
                    var t = line.Trim();
                    if (t.Length == 0 || t.StartsWith('#')) continue;
                    try { listed.Add(Path.GetFullPath(Path.Combine(dir, t))); } catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        // the same game in two formats (game.cue and game.chd): the one that comes first in the platform's list
        foreach (var group in files.Where(f => !listed.Contains(Path.GetFullPath(f)))
                     .GroupBy(f => Path.Combine(Path.GetDirectoryName(f)!, Path.GetFileNameWithoutExtension(f)), StringComparer.OrdinalIgnoreCase))
            result.Add(group.OrderBy(f => priority[Path.GetExtension(f)]).First());
        result.Sort(StringComparer.OrdinalIgnoreCase);
        return result.Count > limit ? result.GetRange(0, limit) : result;
    }
}
