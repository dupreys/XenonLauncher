using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace XenonLauncher.Core.Emulation;

/// <summary>What the settings screen shows about one ES-DE system: where its games are, how many, and what can open them.</summary>
public sealed record EsdeSystemInfo(string Name, string FullName, string Folder, int Count, IReadOnlyList<string> Available, string? Chosen, bool Off);

/// <summary>
/// Games of the emulators: every ROM in the folders the user set for RetroArch, and in the systems of the ES-DE installations that were added.
/// Each is opened with the command of its platform.
/// </summary>
public sealed class EmulatorProvider : IGameProvider
{
    public const string ProviderName = "Emulator";

    /// <summary>The systems found in the last reading of each ES-DE installation (by emulator id), for the settings screen.</summary>
    public static readonly ConcurrentDictionary<string, IReadOnlyList<EsdeSystemInfo>> EsdeSystems = new();

    private sealed record Cmd(string Exe, List<string> Args, string WorkDir);

    private readonly Func<IReadOnlyList<EmulatorEntry>> _emulators;
    private readonly Func<IReadOnlyList<RomFolder>> _folders;
    private readonly Func<IReadOnlyDictionary<string, string>> _esdeChoices;
    private readonly Dictionary<string, Cmd> _commands = new();
    private readonly object _lock = new();

    private readonly Func<bool>? _launchBox;
    private readonly Func<IReadOnlyDictionary<string, string>>? _perGame;

    public EmulatorProvider(Func<IReadOnlyList<EmulatorEntry>> emulators, Func<IReadOnlyList<RomFolder>> folders, Func<IReadOnlyDictionary<string, string>> esdeChoices, Func<bool>? launchBox = null, Func<IReadOnlyDictionary<string, string>>? perGame = null)
    {
        _launchBox = launchBox;
        _perGame = perGame;
        _emulators = emulators;
        _folders = folders;
        _esdeChoices = esdeChoices;
    }

    public string Name => ProviderName;

    public bool IsAvailable => _emulators().Count > 0;

    /// <summary>The emulator that opens a folder's games and, for RetroArch, the core; null when none can.</summary>
    public static (EmulatorEntry Emulator, string? Core)? Resolve(RomFolder folder, IReadOnlyList<EmulatorEntry> emulators)
    {
        var platform = Platforms.Find(folder.Platform);
        if (platform is null) return null;
        var candidates = folder.EmulatorId is { Length: > 0 } id ? emulators.Where(e => e.Id == id) : emulators;
        foreach (var emulator in candidates)
        {
            if (!File.Exists(emulator.ExePath)) continue;
            switch (emulator.Kind)
            {
                case "RetroArch":
                    var installed = RetroArch.InstalledCores(emulator.ExePath);
                    var core = folder.Core is { Length: > 0 } chosen && installed.Contains(chosen, StringComparer.OrdinalIgnoreCase)
                        ? chosen
                        : RetroArch.CoresFor(platform, installed).FirstOrDefault();
                    if (core is not null) return (emulator, core);
                    break;
                case "Standalone":
                    if (Standalone.ById(emulator.Profile) is { } def && def.Platforms.Contains(platform.Key)) return (emulator, null);
                    break;
                case "Custom":
                    if (folder.EmulatorId == emulator.Id) return (emulator, null); // a custom emulator only opens what it was chosen for
                    break;
            }
        }
        return null;
    }

    /// <summary>What can open a game of this platform, for the per-game choice: (label, value "emulatorId|core"). The first is the usual, "automatic" one.</summary>
    public static List<(string Label, string Value)> Choices(Platform platform, IReadOnlyList<EmulatorEntry> emulators)
    {
        var list = new List<(string, string)>();
        foreach (var e in emulators.Where(e => File.Exists(e.ExePath)))
        {
            if (e.Kind == "RetroArch")
                foreach (var core in RetroArch.CoresFor(platform, RetroArch.InstalledCores(e.ExePath))) list.Add(($"{e.Name} · {core}", e.Id + "|" + core));
            else if (e.Kind == "Standalone" && Standalone.ById(e.Profile ?? Standalone.Identify(e.ExePath)?.Id) is { } def && def.Platforms.Contains(platform.Key)) list.Add((e.Name, e.Id + "|"));
        }
        return list;
    }

    /// <summary>The emulator and core of a per-game choice; null when it no longer exists (the platform's choice is used then).</summary>
    private static (EmulatorEntry Emulator, string? Core)? ResolveChoice(Platform platform, IReadOnlyList<EmulatorEntry> emulators, string value)
    {
        var bar = value.IndexOf('|');
        var id = bar < 0 ? value : value[..bar];
        var core = bar < 0 || bar == value.Length - 1 ? null : value[(bar + 1)..];
        foreach (var (_, v) in Choices(platform, emulators))
            if (v == value) return (emulators.First(e => e.Id == id), core);
        return null;
    }

    public Task<IReadOnlyList<Game>> GetGamesAsync(CancellationToken cancellationToken = default) => Task.Run<IReadOnlyList<Game>>(() =>
    {
        var games = new List<Game>();
        var commands = new Dictionary<string, Cmd>();
        var emulators = _emulators();
        var perGame = _perGame?.Invoke() ?? new Dictionary<string, string>();

        foreach (var folder in _folders())
        {
            if (cancellationToken.IsCancellationRequested) break;
            var platform = Platforms.Find(folder.Platform);
            if (platform is null || Resolve(folder, emulators) is not { } found) continue;
            var (defaultEmulator, defaultCore) = found;
            foreach (var rom in Platforms.FindRoms(platform, folder.Folder))
            {
                var id = IdOf(rom);
                if (commands.ContainsKey(id)) continue;
                var (emulator, core) = (defaultEmulator, defaultCore);
                if (perGame.TryGetValue(id, out var chosen) && ResolveChoice(platform, emulators, chosen) is { } picked) (emulator, core) = picked; // this game has its own emulator
                var title = Platforms.TitleFromFile(rom);
                var lb = LaunchBox.Lookup(platform.Key, title);
                games.Add(new Game(ProviderName, id, title)
                {
                    ExecutablePath = emulator.ExePath, // the process that stands for the game (to know when it is open)
                    OriginalName = title,
                    CoverPath = LaunchBox.CoverPath(lb),
                    BackdropPath = LaunchBox.BackdropPath(lb),
                    LogoPath = LaunchBox.LogoPath(lb),
                    Platform = platform.Key,
                    PlatformName = platform.Name,
                    PlatformShort = platform.Short,
                    RomPath = rom,
                    EmulatorName = core is null ? emulator.Name : emulator.Name + " (" + core + ")",
                });
                var args = core is null ? Standalone.Arguments(emulator, rom) : RetroArch.Arguments(emulator.ExePath, core, rom);
                commands[id] = new Cmd(emulator.ExePath, args, Path.GetDirectoryName(emulator.ExePath)!);
            }
        }

        var own = emulators.Where(e => e.Kind == "RetroArch" && File.Exists(e.ExePath)).GroupBy(e => "RETROARCH").ToDictionary(g => g.Key, g => g.First().ExePath);
        foreach (var entry in emulators.Where(e => e.Kind == "ESDE"))
        {
            if (cancellationToken.IsCancellationRequested) break;
            ReadEsde(entry, own, games, commands, cancellationToken);
        }

        lock (_lock) { _commands.Clear(); foreach (var c in commands) _commands[c.Key] = c.Value; }
        if (_launchBox?.Invoke() == true && games.Count > 0) LaunchBox.Request(games); // description, date, developer, genres and pictures, in the background
        return games;
    }, cancellationToken);

    private static string IdOf(string rom) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(rom.ToLowerInvariant())))[..16];

    private void ReadEsde(EmulatorEntry entry, IReadOnlyDictionary<string, string> own, List<Game> games, Dictionary<string, Cmd> commands, CancellationToken token)
    {
        var install = EsdeInstall.Load(entry.ExePath, own);
        if (install is null) { EsdeSystems.TryRemove(entry.Id, out _); return; }
        var choices = _esdeChoices();
        var infos = new List<EsdeSystemInfo>();
        foreach (var system in install.Systems)
        {
            if (token.IsCancellationRequested) break;
            var folder = install.FolderOf(system);
            if (!Directory.Exists(folder)) continue;
            var roms = Platforms.FindRoms(OrderedExtensions(system.Extensions), folder);
            if (roms.Count == 0) continue;

            var available = install.Available(system);
            choices.TryGetValue(system.Name, out var wanted);
            var off = wanted is { Length: 0 };
            var command = available.FirstOrDefault(c => wanted is { Length: > 0 } && c.Label == wanted) ?? available.FirstOrDefault();
            infos.Add(new EsdeSystemInfo(system.Name, system.FullName, folder, roms.Count, available.Select(c => c.Label).ToList(), command?.Label, off));
            if (off || command is null) continue;

            var names = install.GameNames(system, folder);
            foreach (var rom in roms)
            {
                var id = IdOf(rom);
                if (commands.ContainsKey(id)) continue; // the same ROM already came from a folder set by hand
                var invocation = install.Build(command, rom);
                if (invocation is null) continue;
                var relative = Path.GetRelativePath(folder, rom);
                var title = names.TryGetValue(relative, out var known) ? known : Platforms.TitleFromFile(rom);
                games.Add(new Game(ProviderName, id, title)
                {
                    ExecutablePath = invocation.Exe,
                    OriginalName = title,
                    Platform = "esde:" + system.Name,
                    PlatformName = system.FullName,
                    PlatformShort = EsdeInstall.ShortName(system.Name),
                    RomPath = rom,
                    EmulatorName = string.IsNullOrEmpty(command.Label) ? Path.GetFileNameWithoutExtension(invocation.Exe) : command.Label,
                    CoverPath = install.CoverFor(system, folder, rom) ?? LaunchBox.CoverPath(LaunchBox.Lookup("esde:" + system.Name, title)),
                    BackdropPath = LaunchBox.BackdropPath(LaunchBox.Lookup("esde:" + system.Name, title)),
                    LogoPath = LaunchBox.LogoPath(LaunchBox.Lookup("esde:" + system.Name, title)),
                });
                commands[id] = new Cmd(invocation.Exe, invocation.Args, invocation.WorkDir);
            }
        }
        EsdeSystems[entry.Id] = infos;
    }

    // discs first: when a game is both a playlist and its discs, or a .cue and a .chd, the first format in this list is the one shown
    private static readonly string[] Preferred = { ".m3u", ".cue", ".gdi", ".chd", ".cdi", ".ccd", ".iso", ".pbp", ".cso" };

    private static List<string> OrderedExtensions(string[] extensions) =>
        Preferred.Where(extensions.Contains).Concat(extensions.Where(e => !Preferred.Contains(e))).ToList();

    public void Launch(Game game, string? extraArgs = null)
    {
        if (game.Source != ProviderName) throw new ArgumentException("Not an emulator game.", nameof(game));
        Cmd? cmd;
        lock (_lock) _commands.TryGetValue(game.Id, out cmd);
        if (cmd is null) throw new FileNotFoundException("The game was not found in the ROM folders.", game.RomPath);
        if (!File.Exists(cmd.Exe)) throw new FileNotFoundException("The emulator was not found.", cmd.Exe);
        if (game.RomPath is { Length: > 0 } rom && !File.Exists(rom)) throw new FileNotFoundException("The ROM was not found.", rom);

        EmulatorHotkeys.FreeLauncherCombo(cmd.Exe); // PCSX2 shuts the game down on Select + Start, the launcher's own menu combination
        var info = new ProcessStartInfo(cmd.Exe) { UseShellExecute = false, WorkingDirectory = cmd.WorkDir };
        foreach (var a in cmd.Args) info.ArgumentList.Add(a);
        if (!string.IsNullOrWhiteSpace(extraArgs))
            foreach (var a in EsdeInstall.Tokenize(extraArgs)) info.ArgumentList.Add(a);
        Process.Start(info)?.Dispose();
    }
}
