using System.Diagnostics;
using System.Text.Json;

namespace XenonLauncher.Core.Epic;

/// <summary>
/// Installed Epic Games Store games, read from the launcher's own install manifests
/// (%ProgramData%\Epic\EpicGamesLauncher\Data\Manifests\*.item). No Epic account or API is needed.
/// </summary>
public sealed class EpicProvider : IGameProvider
{
    public const string ProviderName = "Epic";

    private readonly string? _manifestDir;

    public EpicProvider() : this(DefaultManifestDirectory()) { }

    public EpicProvider(string? manifestDir) =>
        _manifestDir = manifestDir is not null && Directory.Exists(manifestDir) ? manifestDir : null;

    public string Name => ProviderName;

    public bool IsAvailable => _manifestDir is not null || Legendary.InstalledGames().Count > 0;

    public static string? DefaultManifestDirectory()
    {
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        return string.IsNullOrEmpty(programData)
            ? null
            : Path.Combine(programData, "Epic", "EpicGamesLauncher", "Data", "Manifests");
    }

    public Task<IReadOnlyList<Game>> GetGamesAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var games = _manifestDir is null ? new List<Game>() : ReadInstalledGames(_manifestDir).ToList();
            // The games the launcher installed itself (through Legendary) have no record in the Epic launcher.
            foreach (var l in Legendary.InstalledGames())
            {
                if (games.Any(g => string.Equals(g.Id, l.AppName, StringComparison.OrdinalIgnoreCase))) continue;
                games.Add(new Game(ProviderName, l.AppName, l.Title)
                {
                    Version = l.Version,
                    InstallPath = l.Path,
                    ExecutablePath = l.Executable is { Length: > 0 } exe ? Path.Combine(l.Path, exe) : null,
                });
            }
            return (IReadOnlyList<Game>)games.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }, cancellationToken);
    }

    public static IReadOnlyList<Game> ReadInstalledGames(string manifestDir)
    {
        var games = new List<Game>();
        foreach (var file in Directory.EnumerateFiles(manifestDir, "*.item"))
        {
            try
            {
                if (ParseManifest(File.ReadAllText(file)) is { } game) games.Add(game);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // being rewritten by the Epic launcher; the next refresh picks it up
            }
        }
        return games.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>An install the Epic launcher is doing right now.</summary>
    public sealed record EpicInstallInProgress(string Id, string Name, string? Location, long Size);

    /// <summary>
    /// The installs the Epic launcher is doing (or has paused): their records are in Manifests\Pending, or in Manifests with
    /// bIsIncompleteInstall. A record that disappears without the game being installed means the install was cancelled.
    /// </summary>
    public static IReadOnlyList<EpicInstallInProgress> ReadIncompleteInstalls(string manifestDir)
    {
        var list = new List<EpicInstallInProgress>();
        var folders = new List<(string Path, bool Pending)> { (manifestDir, false) };
        var pending = Path.Combine(manifestDir, "Pending");
        if (Directory.Exists(pending)) folders.Add((pending, true));
        foreach (var (folder, isPending) in folders)
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*.item"))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(file));
                    var root = doc.RootElement;
                    var incomplete = root.TryGetProperty("bIsIncompleteInstall", out var flag) && flag.ValueKind == JsonValueKind.True;
                    if (!incomplete && !isPending) continue;
                    string? Str(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                    long Num(string name) => root.TryGetProperty(name, out var v) && v.TryGetInt64(out var n) ? n : 0;
                    var id = Str("AppName");
                    var name = Str("DisplayName");
                    var main = Str("MainGameAppName");
                    if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name)) continue;
                    if (!string.IsNullOrEmpty(main) && !string.Equals(main, id, StringComparison.OrdinalIgnoreCase)) continue; // DLC
                    if (list.Any(i => string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase))) continue;
                    var size = Num("DownloadSize") > 0 ? Num("DownloadSize") : Num("InstallSize");
                    list.Add(new EpicInstallInProgress(id, name, Str("InstallLocation"), size));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
            }
        }
        return list;
    }

    /// <summary>Size of everything the Epic launcher has written for an install so far (game files and the staged chunks in .egstore).</summary>
    public static long BytesOnDisk(string? location)
    {
        try
        {
            if (string.IsNullOrEmpty(location) || !Directory.Exists(location)) return 0;
            long total = 0;
            foreach (var file in new DirectoryInfo(location).EnumerateFiles("*", SearchOption.AllDirectories)) total += file.Length;
            return total;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// <summary>Turns one manifest into a game, or null for DLC, half-finished installs and broken files.</summary>
    public static Game? ParseManifest(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string? Str(string name) =>
                root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            bool Bool(string name) =>
                root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

            var appName = Str("AppName");
            var name = Str("DisplayName");
            if (string.IsNullOrWhiteSpace(appName) || string.IsNullOrWhiteSpace(name)) return null;
            if (Bool("bIsIncompleteInstall")) return null;

            var main = Str("MainGameAppName");
            if (!string.IsNullOrEmpty(main) && !string.Equals(main, appName, StringComparison.OrdinalIgnoreCase))
                return null; // DLC

            var size = root.TryGetProperty("InstallSize", out var s) && s.TryGetInt64(out var bytes) ? bytes : 0;
            var location = Str("InstallLocation");
            var exe = Str("LaunchExecutable");

            return new Game(ProviderName, appName, name, null, size)
            {
                CatalogNamespace = Str("CatalogNamespace"),
                CatalogItemId = Str("CatalogItemId"),
                Version = Str("AppVersionString"),
                InstallPath = location,
                ExecutablePath = location is not null && exe is not null ? Path.Combine(location, exe) : null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Launches through the Epic launcher so ownership checks, cloud saves and overlays still work.</summary>
    public void Launch(Game game, string? extraArgs = null)
    {
        if (game.Source != ProviderName) throw new ArgumentException("Not an Epic game.", nameof(game));

        if (Legendary.IsDownloaded && Legendary.IsInstalledByLegendary(game.Id)) { Legendary.Launch(game.Id, extraArgs); return; }

        var uri = LaunchUri(game);
        var exe = FindLauncherExe();
        if (exe is not null && !IsRunning("EpicGamesLauncher"))
        {
            // Start the launcher minimized first so its window does not cover LiteLauncher, then give it the game
            // once it has had a moment to start (a launch request sent too early is dropped).
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Minimized, WorkingDirectory = Path.GetDirectoryName(exe)! })?.Dispose();
            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(6));
                try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose(); }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { /* the overlay times out and says so */ }
            });
            return;
        }

        Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();
    }

    public static bool IsLauncherRunning() => IsRunning("EpicGamesLauncher");

    /// <summary>The Epic Games Launcher program, in its usual install folders; null when not found.</summary>
    public static string? FindLauncherExe()
    {
        foreach (var root in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                 })
        {
            if (string.IsNullOrEmpty(root)) continue;
            foreach (var bits in new[] { "Win64", "Win32" })
            {
                var path = Path.Combine(root, "Epic Games", "Launcher", "Portal", "Binaries", bits, "EpicGamesLauncher.exe");
                if (File.Exists(path)) return path;
            }
        }
        return null;
    }

    private static bool IsRunning(string processName)
    {
        var found = Process.GetProcessesByName(processName);
        var running = found.Length > 0;
        foreach (var p in found) p.Dispose();
        return running;
    }

    public static string LaunchUri(Game game)
    {
        var id = game.CatalogNamespace is not null && game.CatalogItemId is not null
            ? $"{Uri.EscapeDataString(game.CatalogNamespace)}%3A{Uri.EscapeDataString(game.CatalogItemId)}%3A{Uri.EscapeDataString(game.Id)}"
            : Uri.EscapeDataString(game.Id);
        return $"com.epicgames.launcher://apps/{id}?action=launch&silent=true";
    }
}
