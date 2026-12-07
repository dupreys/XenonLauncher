using System.IO;
using XenonLauncher.Core;
using XenonLauncher.Core.Epic;
using XenonLauncher.Core.Steam;

namespace XenonLauncher.App;

/// <summary>
/// Installed games that have a newer build: Epic (Legendary compares versions), GOG games the launcher installed itself and Steam games
/// with an update waiting in the Steam client (read from its manifests, so it is cheap and checked often). Epic and GOG are checked after the
/// library loads, at most every 6 hours.
/// </summary>
internal static class GameUpdates
{
    private static readonly HashSet<string> Keys = new();
    private static readonly object Gate = new();
    private static DateTime _checkedAt = DateTime.MinValue;
    private static bool _checking;

    /// <summary>Raised (interface thread) when the set of games with an update changed.</summary>
    public static event Action? Changed;

    public static bool Has(Game game) { lock (Gate) return Keys.Contains(GameSorter.Key(game)); }

    public static int Count { get { lock (Gate) return Keys.Count; } }

    public static void Clear(Game game)
    {
        bool removed;
        lock (Gate) removed = Keys.Remove(GameSorter.Key(game));
        if (removed) System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() => Changed?.Invoke()));
    }

    private static IReadOnlyList<Game> _steamInstalled = Array.Empty<Game>();

    /// <summary>Steam games with an update waiting. Reads only manifest files, so it can run as often as the library loads (and again every
    /// half minute with the games from the last call).</summary>
    public static async Task CheckSteamAsync(string? steamPath, IReadOnlyList<Game>? installed, Action<IReadOnlyList<string>>? announce)
    {
        if (steamPath is null) return;
        if (installed is not null) _steamInstalled = installed.Where(g => g.Source == "Steam").ToList();
        var games = _steamInstalled;
        if (games.Count == 0) return;
        var pending = await Task.Run(() => SteamDownloads.PendingUpdates(steamPath));
        var found = games.Where(g => pending.Contains(g.Id)).ToDictionary(GameSorter.Key, g => g.Name);
        List<string> fresh;
        bool changed;
        lock (Gate)
        {
            var before = Keys.Where(k => k.StartsWith("Steam:", StringComparison.Ordinal)).ToHashSet();
            fresh = found.Where(f => !before.Contains(f.Key)).Select(f => f.Value).ToList();
            changed = !before.SetEquals(found.Keys);
            Keys.RemoveWhere(k => k.StartsWith("Steam:", StringComparison.Ordinal));
            foreach (var key in found.Keys) Keys.Add(key);
        }
        if (!changed) return;
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            Changed?.Invoke();
            if (fresh.Count > 0) announce?.Invoke(fresh);
        }));
    }

    /// <summary>Looks for updates; <paramref name="announce"/> gets the names of games that newly have one.</summary>
    public static async Task CheckAsync(LibraryService library, IReadOnlyList<Game> installed, Action<IReadOnlyList<string>>? announce, bool force = false)
    {
        if (_checking || (!force && DateTime.UtcNow - _checkedAt < TimeSpan.FromHours(6))) return;
        _checking = true;
        try
        {
            var found = new Dictionary<string, string>(); // key -> name
            if (Legendary.IsDownloaded && installed.Any(g => g.Source == "Epic"))
            {
                try
                {
                    foreach (var appName in await Legendary.GamesWithUpdateAsync())
                        if (installed.FirstOrDefault(g => g.Source == "Epic" && string.Equals(g.Id, appName, StringComparison.OrdinalIgnoreCase)) is { } game)
                            found[GameSorter.Key(game)] = game.Name;
                }
                catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException or OperationCanceledException) { }
            }

            foreach (var own in App.Settings.GogInstalls.Take(12))
            {
                if (string.IsNullOrEmpty(own.Version)) continue;
                if (installed.FirstOrDefault(g => g.Source == "GOG" && g.Id == own.Id) is not { } game) continue;
                var latest = await DownloadCenter.GogLatestVersionAsync(library, own.Id);
                if (latest is not null && !string.Equals(latest, own.Version, StringComparison.Ordinal)) found[GameSorter.Key(game)] = game.Name;
            }

            _checkedAt = DateTime.UtcNow;
            List<string> fresh;
            lock (Gate)
            {
                fresh = found.Where(f => !Keys.Contains(f.Key)).Select(f => f.Value).ToList();
                Keys.RemoveWhere(k => !k.StartsWith("Steam:", StringComparison.Ordinal));
                foreach (var key in found.Keys) Keys.Add(key);
            }
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                Changed?.Invoke();
                if (fresh.Count > 0) announce?.Invoke(fresh);
            }));
        }
        finally { _checking = false; }
    }
}
