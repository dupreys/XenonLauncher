using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using XenonLauncher.Core.GameAchievements;
using XenonLauncher.Core.Settings;

namespace XenonLauncher.Core.Emulation;

/// <summary>
/// RetroAchievements (retroachievements.org): the achievements of the emulated games. It needs the person's user name and Web API key
/// (retroachievements.org > Settings > Keys). A game is found by the hash of its ROM when the console allows a simple hash, else by its title
/// among the games of that console that have achievements; the answer is the same <see cref="AchievementSet"/> the Steam and Epic games use.
/// </summary>
public static class RetroAchievements
{
    private const string Api = "https://retroachievements.org/API/";
    private const string Media = "https://media.retroachievements.org";

    // the console ids of retroachievements.org for each of our platform keys
    private static readonly Dictionary<string, int[]> Consoles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["nes"] = new[] { 7 }, ["snes"] = new[] { 3 }, ["gb"] = new[] { 4, 6 }, ["gba"] = new[] { 5 }, ["nds"] = new[] { 18 }, ["n64"] = new[] { 2 },
        ["gamecube"] = new[] { 16 }, ["wii"] = new[] { 19 }, ["wiiu"] = new[] { 20 }, ["mastersystem"] = new[] { 11, 15 }, ["megadrive"] = new[] { 1, 10 },
        ["segacd"] = new[] { 9 }, ["saturn"] = new[] { 39 }, ["dreamcast"] = new[] { 40 }, ["ps1"] = new[] { 12 }, ["ps2"] = new[] { 21 }, ["psp"] = new[] { 41 },
        ["atari2600"] = new[] { 25 }, ["pcengine"] = new[] { 8, 76 }, ["lynx"] = new[] { 13 }, ["neogeo"] = new[] { 56 }, ["arcade"] = new[] { 27 },
    };

    private sealed class ListedGame
    {
        public int Id { get; set; }
        public string Title { get; set; } = "";
        public int NumAchievements { get; set; }
        public List<string> Hashes { get; set; } = new();
    }

    private static readonly SemaphoreSlim ListGate = new(1, 1);
    private static readonly object IdLock = new();
    private static Dictionary<string, int>? _ids;

    private static string Dir => Path.Combine(SettingsStore.DefaultDirectory, "retroachievements");

    public static bool Supports(Game game) => game.Source == "Emulator" && LaunchBox.KeyOf(game.Platform) is { } key && Consoles.ContainsKey(key);

    public static bool HasCredentials(string? user, string? key) => !string.IsNullOrWhiteSpace(user) && !string.IsNullOrWhiteSpace(key);

    // ---- The achievements of one game ---------------------------------------------------------------------------------------

    public static async Task<AchievementSet> FetchAsync(HttpClient http, Game game, string? user, string? apiKey, CancellationToken ct = default)
    {
        if (!HasCredentials(user, apiKey)) return AchievementSet.Failed("rakey");
        if (!Supports(game)) return AchievementSet.Failed("none");
        try
        {
            var gameId = await Task.Run(() => FindGameIdAsync(http, game, apiKey!, ct), ct).ConfigureAwait(false); // reading lists and ROMs must never run on the window thread
            if (gameId is null) return AchievementSet.Failed("none");
            if (gameId == 0) return AchievementSet.Failed("nomatch");

            var url = $"{Api}API_GetGameInfoAndUserProgress.php?y={Uri.EscapeDataString(apiKey!)}&u={Uri.EscapeDataString(user!)}&g={gameId}";
            using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return AchievementSet.Failed("rabadkey");
            if (!response.IsSuccessStatusCode) return AchievementSet.Failed("fetch");
            return Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException)
        {
            if (ct.IsCancellationRequested) throw;
            return AchievementSet.Failed("fetch");
        }
    }

    public static AchievementSet Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return AchievementSet.Failed("fetch");
        if (root.TryGetProperty("Error", out _) || root.TryGetProperty("message", out _) && !root.TryGetProperty("Achievements", out _)) return AchievementSet.Failed("rabadkey");
        if (!root.TryGetProperty("Achievements", out var list) || list.ValueKind != JsonValueKind.Object) return AchievementSet.Failed("none");

        string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        double Num(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? d : double.TryParse(v.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var p) ? p : 0 : 0;

        var players = Num(root, "NumDistinctPlayers");
        var items = new List<(int Order, Achievement A)>();
        foreach (var prop in list.EnumerateObject())
        {
            var a = prop.Value;
            var id = Str(a, "ID") ?? (a.TryGetProperty("ID", out var idv) ? idv.ToString() : prop.Name);
            var badge = Str(a, "BadgeName");
            var earned = Str(a, "DateEarnedHardcore") ?? Str(a, "DateEarned");
            DateTimeOffset? when = earned is not null && DateTimeOffset.TryParse(earned, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null;
            var unlocked = earned is not null;
            var icon = badge is null ? null : $"{Media}/Badge/{badge}{(unlocked ? "" : "_lock")}.png";
            double? rarity = players > 0 ? Math.Round(Num(a, "NumAwarded") * 100.0 / players, 1) : null;
            var title = Str(a, "Title") ?? id;
            var points = (int)Num(a, "Points");
            var description = Str(a, "Description");
            items.Add(((int)Num(a, "DisplayOrder"), new Achievement(id, title, (description ?? "") + (points > 0 ? $" ({points} pts)" : ""), icon, unlocked, when, false, rarity)));
        }
        if (items.Count == 0) return AchievementSet.Failed("none");
        var ordered = items.OrderBy(i => i.Order).Select(i => i.A).ToList();
        return new AchievementSet { Items = SortLikeSteam(ordered) };
    }

    private static List<Achievement> SortLikeSteam(List<Achievement> items) =>
        items.Select((a, i) => (a, i)).OrderBy(p => p.a.Unlocked ? 0 : 1).ThenByDescending(p => p.a.UnlockedAt ?? DateTimeOffset.MinValue).ThenBy(p => p.i).Select(p => p.a).ToList();

    // ---- Finding the game ---------------------------------------------------------------------------------------------------

    /// <summary>The id of the game at retroachievements.org: null (could not ask), 0 (it has no achievements there) or the id. Runs on a worker thread.</summary>
    private static async Task<int?> FindGameIdAsync(HttpClient http, Game game, string apiKey, CancellationToken ct)
    {
        LoadIds();
        var idKey = game.Id;
        lock (IdLock) if (_ids!.TryGetValue(idKey, out var known)) return known;

        var platformKey = LaunchBox.KeyOf(game.Platform)!;
        var indexes = new List<ConsoleIndex>();
        foreach (var console in Consoles[platformKey])
        {
            var index = await IndexAsync(http, console, apiKey, ct).ConfigureAwait(false);
            if (index is null) return null; // no connection: try again later, remember nothing
            indexes.Add(index);
        }

        // the title first (cheap, no file to read); the hash of the ROM only when the title finds nothing
        ListedGame? found = null;
        var wanted = LaunchBox.Normalize(game.OriginalName ?? game.Name);
        if (wanted.Length > 0)
        {
            foreach (var index in indexes) if (index.ByTitle.TryGetValue(wanted, out var hit) && (found is null || hit.NumAchievements > found.NumAchievements)) found = hit;
            // the same game with a subtitle on one side only ("Sonic the Hedgehog" / "Sonic the Hedgehog: Special Edition")
            if (found is null && wanted.Length >= 8)
                found = indexes.SelectMany(x => x.Titles).Where(t => t.Key.Length >= 8 && (t.Key.StartsWith(wanted, StringComparison.Ordinal) || wanted.StartsWith(t.Key, StringComparison.Ordinal)))
                    .OrderBy(t => Math.Abs(t.Key.Length - wanted.Length)).ThenByDescending(t => t.Game.NumAchievements).Select(t => t.Game).FirstOrDefault();
        }
        if (found is null && game.RomPath is { Length: > 0 } rom && RomHash.Compute(platformKey, rom) is { } hash)
            foreach (var index in indexes) if (index.ByHash.TryGetValue(hash, out var byHash)) { found = byHash; break; }

        var id = found?.Id ?? 0;
        lock (IdLock) _ids![idKey] = id;
        if (id > 0) SaveIdsSoon(); // "not found" is only remembered until the launcher closes: a better match or a new key may fix it
        return id;
    }

    /// <summary>The games of one console, read once and kept in memory with the lookups ready (reading the list for every game made the launcher slow).</summary>
    private sealed class ConsoleIndex
    {
        public Dictionary<string, ListedGame> ByTitle { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, ListedGame> ByHash { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<(string Key, ListedGame Game)> Titles { get; } = new();
    }

    private static readonly Dictionary<int, ConsoleIndex> Indexes = new();

    private static async Task<ConsoleIndex?> IndexAsync(HttpClient http, int console, string apiKey, CancellationToken ct)
    {
        await ListGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (Indexes.TryGetValue(console, out var ready)) return ready;
            var games = await GameListAsync(http, console, apiKey, ct).ConfigureAwait(false);
            if (games is null) return null;
            var index = new ConsoleIndex();
            foreach (var g in games)
            {
                foreach (var h in g.Hashes) index.ByHash.TryAdd(h, g);
                if (g.Title.StartsWith('~') || g.Title.Contains("[Subset", StringComparison.OrdinalIgnoreCase)) continue;
                var key = TitleKey(g.Title);
                if (key.Length == 0) continue;
                index.Titles.Add((key, g));
                if (!index.ByTitle.TryGetValue(key, out var old) || g.NumAchievements > old.NumAchievements) index.ByTitle[key] = g;
            }
            Indexes[console] = index;
            return index;
        }
        finally { ListGate.Release(); }
    }

    /// <summary>The title as the launcher writes it: retroachievements.org says "Legend of Zelda, The - A Link to the Past".</summary>
    private static string TitleKey(string title)
    {
        var fixedTitle = System.Text.RegularExpressions.Regex.Replace(title, @"^(.*?), (The|A|An)\b(.*)$", "$2 $1$3");
        return LaunchBox.Normalize(fixedTitle);
    }

    /// <summary>Checks the user name and key against retroachievements.org: the name the site knows and the points, or why it failed.</summary>
    public static async Task<(bool Ok, string Message, string? Name)> VerifyAsync(HttpClient http, string? user, string? apiKey, CancellationToken ct = default)
    {
        if (!HasCredentials(user, apiKey)) return (false, "Falta o usuário ou a chave.", null);
        try
        {
            using var response = await http.GetAsync($"{Api}API_GetUserSummary.php?y={Uri.EscapeDataString(apiKey!)}&u={Uri.EscapeDataString(user!)}&g=0&a=0", ct);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return (false, "O RetroAchievements não aceitou a chave.", null);
            if (!response.IsSuccessStatusCode) return (false, "Não consegui falar com o RetroAchievements.", null);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return (false, "Usuário não encontrado no RetroAchievements.", null);
            if (root.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String && !root.TryGetProperty("User", out _)) return (false, message.GetString() ?? "O RetroAchievements recusou o acesso.", null);
            var name = root.TryGetProperty("User", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
            if (string.IsNullOrEmpty(name)) return (false, "Usuário não encontrado no RetroAchievements.", null);
            var points = root.TryGetProperty("TotalPoints", out var tp) && tp.ValueKind == JsonValueKind.Number ? tp.GetInt32() : 0;
            return (true, $"{name} · {points:N0} pts", name);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { return (false, "Não consegui falar com o RetroAchievements.", null); }
    }

    private static async Task<List<ListedGame>?> GameListAsync(HttpClient http, int console, string apiKey, CancellationToken ct)
    {
        var file = Path.Combine(Dir, $"games-{console}.json");
        try
        {
            if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromDays(14))
            {
                try { return JsonSerializer.Deserialize<List<ListedGame>>(await File.ReadAllTextAsync(file, ct).ConfigureAwait(false)); }
                catch (JsonException) { }
            }
            using var response = await http.GetAsync($"{Api}API_GetGameList.php?y={Uri.EscapeDataString(apiKey)}&i={console}&f=1&h=1", ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
            var list = new List<ListedGame>();
            foreach (var g in doc.RootElement.EnumerateArray())
            {
                if (!g.TryGetProperty("ID", out var id) || !g.TryGetProperty("Title", out var title)) continue;
                var item = new ListedGame
                {
                    Id = id.ValueKind == JsonValueKind.Number ? id.GetInt32() : int.TryParse(id.ToString(), out var n) ? n : 0,
                    Title = title.GetString() ?? "",
                    NumAchievements = g.TryGetProperty("NumAchievements", out var na) && na.ValueKind == JsonValueKind.Number ? na.GetInt32() : 0,
                };
                if (g.TryGetProperty("Hashes", out var hashes) && hashes.ValueKind == JsonValueKind.Array)
                    item.Hashes = hashes.EnumerateArray().Select(h => h.GetString()).OfType<string>().ToList();
                if (item.Id > 0 && item.Title.Length > 0) list.Add(item);
            }
            Directory.CreateDirectory(Dir);
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(list), ct).ConfigureAwait(false);
            return list;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    private static void LoadIds()
    {
        lock (IdLock)
        {
            if (_ids is not null) return;
            _ids = new(StringComparer.Ordinal);
            try
            {
                var file = Path.Combine(Dir, "ids2.json");
                if (File.Exists(file) && JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(file)) is { } saved) _ids = new(saved, StringComparer.Ordinal);
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        }
    }

    private static int _saveQueued;

    /// <summary>Writes the ids a few seconds later (one write for many games instead of one per game).</summary>
    private static void SaveIdsSoon()
    {
        if (Interlocked.Exchange(ref _saveQueued, 1) == 1) return;
        _ = Task.Run(async () => { await Task.Delay(4000).ConfigureAwait(false); Interlocked.Exchange(ref _saveQueued, 0); SaveIds(); });
    }

    private static void SaveIds()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            string json;
            lock (IdLock) json = JsonSerializer.Serialize(_ids!.Where(p => p.Value > 0).ToDictionary(p => p.Key, p => p.Value));
            File.WriteAllText(Path.Combine(Dir, "ids2.json"), json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Forgets the games found (a new user name / key, or a game list that changed).</summary>
    public static void Reset()
    {
        lock (IdLock) _ids = new(StringComparer.Ordinal);
        lock (Indexes) Indexes.Clear();
        try
        {
            if (Directory.Exists(Dir)) foreach (var f in Directory.GetFiles(Dir, "*.json")) File.Delete(f);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>The hash retroachievements.org keeps for the ROMs of the consoles where it is simple (the whole file, or the file without its header). ROMs inside a .zip are read too.</summary>
public static class RomHash
{
    private const long Limit = 40L * 1024 * 1024;

    private static byte[]? Read(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".7z" or ".rar" or ".chd" or ".cue" or ".iso" or ".gdi" or ".cso") return null;
        if (ext == ".zip")
        {
            using var zip = System.IO.Compression.ZipFile.OpenRead(path);
            var entry = zip.Entries.Where(e => e.Length > 0 && e.Length <= Limit).OrderByDescending(e => e.Length).FirstOrDefault();
            if (entry is null) return null;
            using var stream = entry.Open();
            using var memory = new MemoryStream((int)entry.Length);
            stream.CopyTo(memory);
            return memory.ToArray();
        }
        var info = new FileInfo(path);
        return info.Exists && info.Length <= Limit ? File.ReadAllBytes(path) : null;
    }

    public static string? Compute(string platformKey, string path)
    {
        try
        {
            if (platformKey is not ("nes" or "snes" or "n64" or "gb" or "gba" or "megadrive" or "mastersystem" or "atari2600" or "lynx" or "pcengine")) return null;
            var data = Read(path);
            if (data is null) return null;
            var start = 0;
            switch (platformKey)
            {
                case "nes": if (data.Length > 16 && data[0] == 'N' && data[1] == 'E' && data[2] == 'S' && data[3] == 0x1A) start = 16; break;
                case "snes": if (data.Length % 1024 == 512) start = 512; break;
                case "lynx": if (data.Length > 64 && data[0] == 'L' && data[1] == 'Y' && data[2] == 'N' && data[3] == 'X') start = 64; break;
                case "pcengine": if (data.Length % 1024 == 512) start = 512; break;
                case "n64":
                    if (data.Length > 4)
                    {
                        if (data[0] == 0x37 && data[1] == 0x80) for (var i = 0; i + 1 < data.Length; i += 2) (data[i], data[i + 1]) = (data[i + 1], data[i]);
                        else if (data[0] == 0x40 && data[1] == 0x12) for (var i = 0; i + 3 < data.Length; i += 4) Array.Reverse(data, i, 4);
                    }
                    break;
            }
            return Convert.ToHexString(MD5.HashData(data.AsSpan(start))).ToLowerInvariant();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OutOfMemoryException or InvalidDataException) { return null; }
    }
}
