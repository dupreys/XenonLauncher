using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace XenonLauncher.Core.Emulation;

public sealed record EsdeCommand(string Label, string Template);

public sealed record EsdeSystem(string Name, string FullName, string FolderTemplate, string[] Extensions, IReadOnlyList<EsdeCommand> Commands);

/// <summary>How to start one game: the program, its arguments one by one (spaces in paths need no quotes) and the folder to start in.</summary>
public sealed record Invocation(string Exe, List<string> Args, string WorkDir);

/// <summary>
/// An ES-DE (EmulationStation Desktop Edition) installation, read from its own files: the systems and their launch commands (es_systems.xml, the
/// bundled one and the person's custom_systems), where each emulator is (es_find_rules.xml) and the ROM folder (es_settings.xml).
/// The launcher then opens the games itself with those same commands, without going through ES-DE's screen.
/// </summary>
public sealed class EsdeInstall
{
    // systems that are not games of an emulator
    private static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase)
    { "windows", "steam", "epic", "gog", "desktop", "emulators", "ports", "pc", "auto-allgames", "auto-favorites", "auto-lastplayed", "custom-collections" };

    private static readonly Regex EmulatorToken = new(@"%EMULATOR_([A-Za-z0-9_\-]+)%", RegexOptions.Compiled);
    private static readonly Regex CoreToken = new(@"%CORE_([A-Za-z0-9_\-]+)%", RegexOptions.Compiled);

    public string ExePath { get; }
    public string Root { get; }
    public string Home { get; private set; } = "";
    public string RomDirectory { get; private set; } = "";
    public List<EsdeSystem> Systems { get; } = new();

    private readonly Dictionary<string, List<(string Type, string Entry)>> _emulatorRules = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<(string Type, string Entry)>> _coreRules = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string?> _found = new(StringComparer.OrdinalIgnoreCase);
    private readonly IReadOnlyDictionary<string, string> _own;

    private EsdeInstall(string exePath, IReadOnlyDictionary<string, string> ownEmulators)
    {
        ExePath = exePath;
        Root = Path.GetDirectoryName(exePath) ?? "";
        _own = ownEmulators;
    }

    public static bool IsEsde(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
        var name = Path.GetFileName(exePath);
        return name.StartsWith("ES-DE", StringComparison.OrdinalIgnoreCase) || name.StartsWith("EmulationStation", StringComparison.OrdinalIgnoreCase);
    }

    /// <param name="ownEmulators">Emulators the person registered in the launcher (upper-case name, program): used when ES-DE's own rules find nothing (RETROARCH).</param>
    public static EsdeInstall? Load(string exePath, IReadOnlyDictionary<string, string> ownEmulators)
    {
        if (!File.Exists(exePath)) return null;
        var install = new EsdeInstall(exePath, ownEmulators);
        try { install.Read(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException) { return install.Systems.Count > 0 ? install : null; }
        return install;
    }

    private static string UserProfile => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private static string Win(string path) => path.Replace('/', '\\');

    private string ExpandPath(string text)
    {
        var t = text.Trim();
        if (t.StartsWith('~')) t = UserProfile + t[1..];
        t = t.Replace("%ESPATH%", Root, StringComparison.OrdinalIgnoreCase);
        t = Environment.ExpandEnvironmentVariables(t);
        return Win(t);
    }

    private void Read()
    {
        // the ES-DE data folder: beside the program when it is portable, else in the user's folder
        var candidates = new List<string>();
        if (File.Exists(Path.Combine(Root, "portable.txt"))) candidates.Add(Path.Combine(Root, "ES-DE"));
        candidates.Add(Path.Combine(UserProfile, "ES-DE"));
        candidates.Add(Path.Combine(Root, "ES-DE"));
        candidates.Add(Path.Combine(UserProfile, ".emulationstation"));
        Home = candidates.FirstOrDefault(c => File.Exists(Path.Combine(c, "settings", "es_settings.xml")) || File.Exists(Path.Combine(c, "es_settings.xml")))
               ?? candidates.FirstOrDefault(Directory.Exists) ?? candidates[0];

        RomDirectory = Win(Path.Combine(UserProfile, "ROMs"));
        foreach (var settings in new[] { Path.Combine(Home, "settings", "es_settings.xml"), Path.Combine(Home, "es_settings.xml") })
        {
            if (!File.Exists(settings)) continue;
            var rom = XDocument.Load(settings).Descendants("string").FirstOrDefault(x => (string?)x.Attribute("name") == "ROMDirectory")?.Attribute("value")?.Value;
            if (!string.IsNullOrWhiteSpace(rom)) { RomDirectory = ExpandPath(rom); break; }
        }

        var bundled = Path.Combine(Root, "resources", "systems", "windows");
        var custom = Path.Combine(Home, "custom_systems");

        // the person's own file comes first: a system with the same name replaces the bundled one
        var systems = new Dictionary<string, EsdeSystem>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        foreach (var file in new[] { Path.Combine(custom, "es_systems.xml"), Path.Combine(bundled, "es_systems.xml") })
        {
            if (!File.Exists(file)) continue;
            foreach (var node in XDocument.Load(file).Descendants("system"))
            {
                var name = node.Element("name")?.Value.Trim();
                if (string.IsNullOrEmpty(name) || systems.ContainsKey(name)) continue;
                var commands = node.Elements("command").Select(c => new EsdeCommand((string?)c.Attribute("label") ?? "", c.Value.Trim())).Where(c => c.Template.Length > 0).ToList();
                var extensions = (node.Element("extension")?.Value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(e => e.ToLowerInvariant()).Distinct().ToArray();
                if (commands.Count == 0 || extensions.Length == 0) continue;
                systems[name] = new EsdeSystem(name, node.Element("fullname")?.Value.Trim() ?? name, node.Element("path")?.Value.Trim() ?? "%ROMPATH%/" + name, extensions, commands);
                order.Add(name);
            }
        }
        foreach (var name in order.OrderBy(n => systems[n].FullName, StringComparer.CurrentCultureIgnoreCase))
            if (!Skipped.Contains(name)) Systems.Add(systems[name]);

        foreach (var file in new[] { Path.Combine(custom, "es_find_rules.xml"), Path.Combine(bundled, "es_find_rules.xml") })
        {
            if (!File.Exists(file)) continue;
            foreach (var node in XDocument.Load(file).Descendants())
            {
                var kind = node.Name.LocalName;
                if (kind is not ("emulator" or "core")) continue;
                var name = (string?)node.Attribute("name");
                if (string.IsNullOrEmpty(name)) continue;
                var target = kind == "emulator" ? _emulatorRules : _coreRules;
                if (!target.TryGetValue(name, out var list)) target[name] = list = new();
                foreach (var rule in node.Elements("rule"))
                    foreach (var entry in rule.Elements("entry"))
                        if (entry.Value.Trim().Length > 0) list.Add(((string?)rule.Attribute("type") ?? "", entry.Value.Trim()));
            }
        }
    }

    /// <summary>The ROM folder of a system.</summary>
    public string FolderOf(EsdeSystem system) => Win(system.FolderTemplate.Replace("%ROMPATH%", RomDirectory, StringComparison.OrdinalIgnoreCase));

    /// <summary>The program of an emulator ("RETROARCH", "DOLPHIN"), found with ES-DE's own rules; null when it is not installed.</summary>
    public string? FindEmulator(string name)
    {
        if (_found.TryGetValue(name, out var known)) return known;
        string? result = null;
        if (_emulatorRules.TryGetValue(name, out var rules))
        {
            foreach (var (type, entry) in rules)
            {
                if (type.Equals("systempath", StringComparison.OrdinalIgnoreCase)) result = FindOnPath(entry);
                else if (type.Equals("staticpath", StringComparison.OrdinalIgnoreCase)) result = FindStatic(entry);
                if (result is not null) break;
            }
        }
        if (result is null && _own.TryGetValue(name, out var own) && File.Exists(own)) result = own;
        _found[name] = result;
        return result;
    }

    private static string? FindOnPath(string entry)
    {
        var file = entry.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? entry : entry + ".exe";
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try { var full = Path.Combine(dir.Trim().Trim('"'), file); if (File.Exists(full)) return full; }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { }
        }
        return null;
    }

    private string? FindStatic(string entry)
    {
        var path = ExpandPath(entry);
        try
        {
            if (!path.Contains('*') && !path.Contains('?')) return File.Exists(path) ? path : null;
            var dir = Path.GetDirectoryName(path);
            if (dir is null || dir.Contains('*') || !Directory.Exists(dir)) return null; // a wildcard works in the file name only
            return Directory.EnumerateFiles(dir, Path.GetFileName(path)).OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    private string? CoresFolder(string core, string emulatorExe)
    {
        var dir = Path.GetDirectoryName(emulatorExe) ?? "";
        if (_coreRules.TryGetValue(core, out var rules))
            foreach (var (_, entry) in rules)
            {
                var path = ExpandPath(entry.Replace("%EMUDIR%", dir, StringComparison.OrdinalIgnoreCase));
                if (Directory.Exists(path)) return path;
            }
        var own = Path.Combine(dir, "cores");
        return Directory.Exists(own) ? own : null;
    }

    /// <summary>Which commands of the system can be started now (their emulator, and the core when it needs one, are installed).</summary>
    public List<EsdeCommand> Available(EsdeSystem system) => system.Commands.Where(c => Build(c, @"C:\roms\game.rom") is not null).ToList();

    /// <summary>The command with the placeholders filled in (<paramref name="rom"/> may be a made-up path just to test the command); null when something it needs is missing.</summary>
    public Invocation? Build(EsdeCommand command, string rom)
    {
        var tokens = Tokenize(command.Template);
        if (tokens.Count == 0) return null;
        string? emulatorExe = null;
        string? startDir = null;
        var args = new List<string>();
        foreach (var raw in tokens)
        {
            if (raw.StartsWith("%INJECT%", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("%HIDEWINDOW%", StringComparison.OrdinalIgnoreCase)
                || raw.StartsWith("%RUNINBACKGROUND%", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("%ESCAPESPECIALS%", StringComparison.OrdinalIgnoreCase)
                || raw.StartsWith("%PRECOMMAND_", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("%ENABLESHORTCUTS%", StringComparison.OrdinalIgnoreCase))
                continue;

            var text = raw;
            var failed = false;
            text = EmulatorToken.Replace(text, m =>
            {
                var exe = FindEmulator(m.Groups[1].Value);
                if (exe is null) { failed = true; return ""; }
                emulatorExe ??= exe;
                return exe;
            });
            if (failed) return null;
            text = CoreToken.Replace(text, m =>
            {
                var exe = FindEmulator(m.Groups[1].Value);
                var dir = exe is null ? null : CoresFolder(m.Groups[1].Value, exe);
                if (dir is null) { failed = true; return ""; }
                return dir;
            });
            if (failed) return null;

            var romDir = Path.GetDirectoryName(rom) ?? "";
            text = text.Replace("%ESPATH%", Root, StringComparison.OrdinalIgnoreCase)
                .Replace("%EMUPATH%", emulatorExe ?? "", StringComparison.OrdinalIgnoreCase)
                .Replace("%EMUDIR%", emulatorExe is null ? "" : Path.GetDirectoryName(emulatorExe) ?? "", StringComparison.OrdinalIgnoreCase)
                .Replace("%ROMPATH%", RomDirectory, StringComparison.OrdinalIgnoreCase)
                .Replace("%ROMRAWWIN%", rom, StringComparison.OrdinalIgnoreCase)
                .Replace("%ROMRAW%", rom, StringComparison.OrdinalIgnoreCase)
                .Replace("%ROM%", rom, StringComparison.OrdinalIgnoreCase)
                .Replace("%BASENAME%", Path.GetFileNameWithoutExtension(rom), StringComparison.OrdinalIgnoreCase)
                .Replace("%FILENAME%", Path.GetFileName(rom), StringComparison.OrdinalIgnoreCase)
                .Replace("%GAMEDIRRAW%", romDir, StringComparison.OrdinalIgnoreCase)
                .Replace("%GAMEDIR%", romDir, StringComparison.OrdinalIgnoreCase);

            if (text.StartsWith("%STARTDIR%=", StringComparison.OrdinalIgnoreCase)) { startDir = Win(text["%STARTDIR%=".Length..]); continue; }
            args.Add(text);
        }
        if (args.Count == 0 || args[0].Length == 0) return null;
        var program = Win(args[0]);
        args.RemoveAt(0);
        if (!File.Exists(program) && !program.Equals("cmd", StringComparison.OrdinalIgnoreCase) && !program.Equals("cmd.exe", StringComparison.OrdinalIgnoreCase)) return null;
        return new Invocation(program, args, startDir ?? Path.GetDirectoryName(program) ?? Root);
    }

    /// <summary>Splits a command at the spaces that are not inside quotes; the quotes themselves go away (each piece is one argument).</summary>
    public static List<string> Tokenize(string command)
    {
        var list = new List<string>();
        var sb = new StringBuilder();
        var quoted = false;
        var started = false;
        foreach (var ch in command)
        {
            if (ch == '"') { quoted = !quoted; started = true; continue; }
            if (char.IsWhiteSpace(ch) && !quoted)
            {
                if (started) { list.Add(sb.ToString()); sb.Clear(); started = false; }
                continue;
            }
            sb.Append(ch);
            started = true;
        }
        if (started) list.Add(sb.ToString());
        return list;
    }

    // ---- Names and covers that ES-DE itself keeps -------------------------------------------------------------------

    /// <summary>The names of the games ES-DE knows (gamelist.xml, filled by its scraper), by ROM path relative to the system folder.</summary>
    public Dictionary<string, string> GameNames(EsdeSystem system, string systemFolder)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in new[] { Path.Combine(Home, "gamelists", system.Name, "gamelist.xml"), Path.Combine(systemFolder, "gamelist.xml") })
        {
            try
            {
                if (!File.Exists(file)) continue;
                foreach (var game in XDocument.Load(file).Descendants("game"))
                {
                    var path = game.Element("path")?.Value.Trim();
                    var name = game.Element("name")?.Value.Trim();
                    if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(name)) continue;
                    names.TryAdd(Win(path.StartsWith("./", StringComparison.Ordinal) ? path[2..] : path), name);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException) { }
        }
        return names;
    }

    /// <summary>The box art ES-DE downloaded for a game (downloaded_media\system\covers), when there is one.</summary>
    public string? CoverFor(EsdeSystem system, string systemFolder, string rom)
    {
        try
        {
            var relative = Path.ChangeExtension(Path.GetRelativePath(systemFolder, rom), null);
            foreach (var kind in new[] { "covers", "3dboxes" })
                foreach (var ext in new[] { ".jpg", ".png", ".jpeg" })
                {
                    var file = Path.Combine(Home, "downloaded_media", system.Name, kind, relative + ext);
                    if (File.Exists(file)) return file;
                }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { }
        return null;
    }

    /// <summary>The short label for the cover badge: "SNES", "PS1", "GC".</summary>
    public static string ShortName(string systemName) => systemName.ToLowerInvariant() switch
    {
        "psx" => "PS1", "megadrive" or "genesis" => "MD", "mastersystem" => "SMS", "gamecube" => "GC", "segacd" or "megacd" => "MCD", "pcengine" or "tg16" => "PCE",
        "atari2600" => "2600", "atarilynx" => "LYNX", "dreamcast" => "DC", "neogeo" => "NEO", "saturn" => "SAT", "switch" => "NSW", "wiiu" => "WIIU", "gbc" => "GBC",
        "snes" or "sfc" or "snesna" => "SNES", "famicom" => "NES", "fds" => "FDS", "n3ds" => "3DS", "xbox360" => "X360", "psvita" => "VITA",
        var other => other.Length <= 5 ? other.ToUpperInvariant() : other[..4].ToUpperInvariant(),
    };
}
