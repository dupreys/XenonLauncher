using System.Globalization;
using System.IO.Compression;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using XenonLauncher.Core.Settings;

namespace XenonLauncher.Core.Emulation;

/// <summary>What the LaunchBox Games Database knows about one game (only the games the person has are kept).</summary>
public sealed class LaunchBoxEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Overview { get; set; }
    public string? Release { get; set; }
    public string? Developer { get; set; }
    public string? Publisher { get; set; }
    public List<string> Genres { get; set; } = new();
    /// <summary>File names on the database's image server (null: none).</summary>
    public string? Cover { get; set; }
    public string? Backdrop { get; set; }
    public string? Logo { get; set; }
}

/// <summary>
/// Metadata of the emulated games from the LaunchBox Games Database (gamesdb.launchbox-app.com): description, release date, developer, genres and pictures.
/// The database comes as one big file (Metadata.zip); it is downloaded once, read in a stream, and only the games the person has are kept in a small file
/// (launchbox\matches.json). The match is by platform and title (the ROM's name without its tags).
/// </summary>
public static class LaunchBox
{
    private const string MetadataUrl = "https://gamesdb.launchbox-app.com/Metadata.zip";
    private const string ImageBase = "https://images.launchbox-app.com/";

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly HttpClient Http = CreateHttp();
    private static readonly object Lock = new();
    private static Dictionary<string, LaunchBoxEntry>? _entries;
    private static HashSet<string>? _attempted;

    /// <summary>What the settings screen shows ("Baixando 40%", "12 jogos com informações"...). Empty: nothing happened yet.</summary>
    public static string Status { get; private set; } = "";

    public static bool Busy => Gate.CurrentCount == 0;

    /// <summary>Raised when new information or pictures arrived: the lists are built again.</summary>
    public static event Action? Changed;

    private static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("XenonLauncher");
        return http;
    }

    private static string Dir => Path.Combine(SettingsStore.DefaultDirectory, "launchbox");
    private static string ArtDir => Path.Combine(Dir, "art");
    private static string ZipFile => Path.Combine(Dir, "Metadata.zip");
    private static string MatchesFile => Path.Combine(Dir, "matches.json");

    // ---- Platforms and titles ----------------------------------------------------------------------------------------------

    private static readonly Dictionary<string, string[]> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["nes"] = new[] { "Nintendo Entertainment System" },
        ["snes"] = new[] { "Super Nintendo Entertainment System" },
        ["gb"] = new[] { "Nintendo Game Boy", "Nintendo Game Boy Color" },
        ["gba"] = new[] { "Nintendo Game Boy Advance" },
        ["nds"] = new[] { "Nintendo DS" },
        ["n64"] = new[] { "Nintendo 64" },
        ["gamecube"] = new[] { "Nintendo GameCube" },
        ["wii"] = new[] { "Nintendo Wii" },
        ["wiiu"] = new[] { "Nintendo Wii U" },
        ["mastersystem"] = new[] { "Sega Master System", "Sega Game Gear" },
        ["megadrive"] = new[] { "Sega Genesis", "Sega 32X" },
        ["segacd"] = new[] { "Sega CD" },
        ["saturn"] = new[] { "Sega Saturn" },
        ["dreamcast"] = new[] { "Sega Dreamcast" },
        ["ps1"] = new[] { "Sony Playstation" },
        ["ps2"] = new[] { "Sony Playstation 2" },
        ["psp"] = new[] { "Sony PSP" },
        ["atari2600"] = new[] { "Atari 2600" },
        ["pcengine"] = new[] { "NEC TurboGrafx-16", "NEC TurboGrafx-CD" },
        ["lynx"] = new[] { "Atari Lynx" },
        ["neogeo"] = new[] { "SNK Neo Geo AES", "SNK Neo Geo MVS", "SNK Neo Geo CD" },
        ["arcade"] = new[] { "Arcade" },
    };

    // the system names of ES-DE that are not ours
    private static readonly Dictionary<string, string> EsdeKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["psx"] = "ps1", ["genesis"] = "megadrive", ["megadrive"] = "megadrive", ["megacd"] = "segacd", ["segacd"] = "segacd", ["tg16"] = "pcengine", ["pcengine"] = "pcengine",
        ["pcenginecd"] = "pcengine", ["tg-cd"] = "pcengine", ["gbc"] = "gb", ["famicom"] = "nes", ["fds"] = "nes", ["sfc"] = "snes", ["gc"] = "gamecube", ["atarilynx"] = "lynx",
        ["gamegear"] = "mastersystem", ["mame"] = "arcade", ["fbneo"] = "arcade",
    };

    /// <summary>The platform key of an emulated game ("snes", "esde:psx" -> "ps1"); null when LaunchBox has no such platform.</summary>
    public static string? KeyOf(string? platform)
    {
        if (string.IsNullOrWhiteSpace(platform)) return null;
        var name = platform.StartsWith("esde:", StringComparison.OrdinalIgnoreCase) ? platform[5..] : platform;
        if (EsdeKeys.TryGetValue(name, out var mapped)) return mapped;
        return Names.ContainsKey(name) ? name.ToLowerInvariant() : null;
    }

    /// <summary>The title without accents, tags, punctuation and a leading "The", to compare a ROM's name with the database's.</summary>
    public static string Normalize(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return "";
        var text = System.Text.RegularExpressions.Regex.Replace(title, @"[\(\[][^\)\]]*[\)\]]", " ").Replace("&", " and ");
        var sb = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        }
        var s = sb.ToString();
        return s.StartsWith("the", StringComparison.Ordinal) && s.Length > 6 ? s[3..] : s;
    }

    private static string MatchKey(string platformKey, string title) => platformKey + "|" + Normalize(title);

    // ---- What the lists use ------------------------------------------------------------------------------------------------

    private static void Load()
    {
        lock (Lock)
        {
            if (_entries is not null) return;
            _entries = new(StringComparer.Ordinal);
            _attempted = new(StringComparer.Ordinal);
            try
            {
                if (!File.Exists(MatchesFile)) return;
                var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(MatchesFile));
                if (saved is null) return;
                foreach (var e in saved.Entries) _entries[e.Key] = e.Value;
                foreach (var a in saved.Attempted) _attempted.Add(a);
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        }
    }

    private sealed class Saved
    {
        public Dictionary<string, LaunchBoxEntry> Entries { get; set; } = new();
        public List<string> Attempted { get; set; } = new();
    }

    public static LaunchBoxEntry? Lookup(string? platform, string? title)
    {
        if (KeyOf(platform) is not { } key || string.IsNullOrWhiteSpace(title)) return null;
        Load();
        lock (Lock) return _entries!.GetValueOrDefault(MatchKey(key, title));
    }

    public static int KnownCount { get { Load(); lock (Lock) return _entries!.Count; } }

    private static string? ArtFileOf(LaunchBoxEntry entry, string kind, string? name)
    {
        if (name is null) return null;
        var path = Path.Combine(ArtDir, entry.Id + "-" + kind + Path.GetExtension(name).ToLowerInvariant());
        return File.Exists(path) ? path : null;
    }

    public static string? CoverPath(LaunchBoxEntry? e) => e is null ? null : ArtFileOf(e, "cover", e.Cover);
    public static string? BackdropPath(LaunchBoxEntry? e) => e is null ? null : ArtFileOf(e, "backdrop", e.Backdrop);
    public static string? LogoPath(LaunchBoxEntry? e) => e is null ? null : ArtFileOf(e, "logo", e.Logo);

    public static GameDetails? DetailsFor(Game game)
    {
        var e = Lookup(game.Platform, game.OriginalName ?? game.Name);
        if (e is null) return null;
        string? date = null;
        if (e.Release is { Length: > 0 } r) date = DateTime.TryParse(r, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("d", CultureInfo.CurrentCulture) : r;
        var developer = string.Join(", ", new[] { e.Developer, e.Publisher == e.Developer ? null : e.Publisher }.Where(x => !string.IsNullOrWhiteSpace(x)));
        return new GameDetails { Developer = developer.Length == 0 ? null : developer, ReleaseDate = date, Genres = e.Genres, Description = GameInfo.CleanText(e.Overview) };
    }

    // ---- Getting it --------------------------------------------------------------------------------------------------------

    /// <summary>Starts, in the background, the search for the games that were not looked up yet (nothing happens when all were, or while another search runs).</summary>
    public static void Request(IEnumerable<Game> games, bool force = false)
    {
        var wanted = new Dictionary<string, string>(StringComparer.Ordinal); // match key -> platform key
        foreach (var g in games)
            if (KeyOf(g.Platform) is { } key && Normalize(g.OriginalName ?? g.Name) is { Length: > 0 })
                wanted[MatchKey(key, g.OriginalName ?? g.Name)] = key;
        if (wanted.Count == 0) return;
        Load();
        lock (Lock)
        {
            if (force) _attempted!.Clear();
            if (!wanted.Keys.Any(k => !_attempted!.Contains(k)) && !MissingArt(wanted.Keys)) return;
        }
        _ = Task.Run(() => RunAsync(wanted));
    }

    private static bool MissingArt(IEnumerable<string> keys)
    {
        lock (Lock)
            foreach (var key in keys)
                if (_entries!.TryGetValue(key, out var e) &&
                    ((e.Cover is not null && CoverPath(e) is null) || (e.Backdrop is not null && BackdropPath(e) is null) || (e.Logo is not null && LogoPath(e) is null))) return true;
        return false;
    }

    private static async Task RunAsync(Dictionary<string, string> wanted)
    {
        if (!await Gate.WaitAsync(0)) return;
        try
        {
            HashSet<string> todo;
            lock (Lock) todo = wanted.Keys.Where(k => !_attempted!.Contains(k)).ToHashSet(StringComparer.Ordinal);
            var changed = false;
            if (todo.Count > 0)
            {
                Status = "Baixando a base de dados…";
                if (!await EnsureZipAsync()) { Status = "Não consegui baixar a base de dados. Tento de novo mais tarde."; return; }
                Status = "Lendo a base de dados…";
                var found = await Task.Run(() => Parse(todo));
                lock (Lock)
                {
                    foreach (var f in found) _entries![f.Key] = f.Value;
                    foreach (var k in todo) _attempted!.Add(k);
                }
                Save();
                changed = found.Count > 0;
                if (changed) Changed?.Invoke();
            }
            Status = "Baixando as imagens…";
            if (await DownloadArtAsync(wanted.Keys)) changed = true;
            Status = "";
            if (changed) Changed?.Invoke();
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or InvalidDataException or XmlException or TaskCanceledException or UnauthorizedAccessException)
        {
            Status = "Não consegui ler a base de dados do LaunchBox.";
        }
        finally { Gate.Release(); }
    }

    private static async Task<bool> EnsureZipAsync()
    {
        Directory.CreateDirectory(Dir);
        if (File.Exists(ZipFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(ZipFile) < TimeSpan.FromDays(30)) return true;
        var part = ZipFile + ".part";
        try
        {
            using var response = await Http.GetAsync(MetadataUrl, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? 0;
            await using (var source = await response.Content.ReadAsStreamAsync())
            await using (var target = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                long done = 0;
                var lastReport = Environment.TickCount64;
                int read;
                while ((read = await source.ReadAsync(buffer)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read));
                    done += read;
                    if (total > 0 && Environment.TickCount64 - lastReport > 700) { lastReport = Environment.TickCount64; Status = $"Baixando a base de dados… {(int)(done * 100 / total)}%"; }
                }
            }
            using (ZipFile_Open(part)) { } // a broken file is not kept
            File.Move(part, ZipFile, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or InvalidDataException or TaskCanceledException or UnauthorizedAccessException)
        {
            return false;
        }
        finally { try { if (File.Exists(part)) File.Delete(part); } catch (IOException) { } }
    }

    private static ZipArchive ZipFile_Open(string path) => System.IO.Compression.ZipFile.OpenRead(path);

    private static string? Child(XElement e, string name) => e.Element(name)?.Value is { Length: > 0 } v ? v.Trim() : null;

    /// <summary>One read of Metadata.xml: the games of the wanted platforms whose title is wanted, and their pictures.</summary>
    private static Dictionary<string, LaunchBoxEntry> Parse(HashSet<string> wanted)
    {
        var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // LaunchBox platform -> our key
        foreach (var (key, names) in Names) foreach (var n in names) byName[n] = key;

        var found = new Dictionary<string, LaunchBoxEntry>(StringComparer.Ordinal); // match key -> entry
        var keyOfId = new Dictionary<string, string>(StringComparer.Ordinal);
        var images = new Dictionary<string, List<(string File, string Type, string Region)>>(StringComparer.Ordinal);
        var sawImage = false;

        void Read(bool imagesOnly)
        {
            using var zip = System.IO.Compression.ZipFile.OpenRead(ZipFile);
            var entry = zip.GetEntry("Metadata.xml") ?? zip.Entries.FirstOrDefault(e => e.Name.Equals("Metadata.xml", StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidDataException("Metadata.xml is not in the file.");
            using var stream = entry.Open();
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, CheckCharacters = false, IgnoreWhitespace = true });
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element) continue;
                if (reader.Name == "Game" && !imagesOnly)
                {
                    using var sub = reader.ReadSubtree();
                    var el = XElement.Load(sub);
                    if (Child(el, "Platform") is not { } platform || !byName.TryGetValue(platform, out var platformKey)) continue;
                    if (Child(el, "Name") is not { } name || Child(el, "DatabaseID") is not { } id) continue;
                    var key = MatchKey(platformKey, name);
                    if (!wanted.Contains(key) || found.ContainsKey(key)) continue;
                    found[key] = new LaunchBoxEntry
                    {
                        Id = id,
                        Name = name,
                        Overview = Child(el, "Overview"),
                        Release = Child(el, "ReleaseDate") is { Length: >= 10 } d ? d[..10] : Child(el, "ReleaseYear"),
                        Developer = Child(el, "Developer"),
                        Publisher = Child(el, "Publisher"),
                        Genres = (Child(el, "Genres") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
                    };
                    keyOfId[id] = key;
                }
                else if (reader.Name == "GameImage")
                {
                    sawImage = true;
                    using var sub = reader.ReadSubtree();
                    var el = XElement.Load(sub);
                    if (Child(el, "DatabaseID") is not { } id || !keyOfId.ContainsKey(id)) continue;
                    if (Child(el, "FileName") is not { } file || Child(el, "Type") is not { } type) continue;
                    if (!images.TryGetValue(id, out var list)) images[id] = list = new();
                    list.Add((file, type, Child(el, "Region") ?? ""));
                }
            }
        }

        Read(false);
        if (found.Count > 0 && images.Count == 0 && !sawImage) Read(true); // the pictures came before the games in this file: once more for them
        else if (found.Count > 0 && images.Count == 0) { /* the file has pictures, none for these games */ }

        foreach (var (key, entry) in found)
        {
            if (!images.TryGetValue(entry.Id, out var list)) continue;
            entry.Cover = Pick(list, "Box - Front", "Box - 3D", "Cart - Front");
            entry.Backdrop = Pick(list, "Fanart - Background", "Screenshot - Gameplay", "Screenshot - Game Title");
            entry.Logo = Pick(list, "Clear Logo");
        }
        return found;

        static string? Pick(List<(string File, string Type, string Region)> list, params string[] types)
        {
            foreach (var type in types)
            {
                var of = list.Where(i => i.Type.Equals(type, StringComparison.OrdinalIgnoreCase)).ToList();
                if (of.Count == 0) continue;
                string[] regions = { "North America", "United States", "World", "Europe", "" };
                foreach (var region in regions)
                    if (of.FirstOrDefault(i => i.Region.Equals(region, StringComparison.OrdinalIgnoreCase)) is { File: not null } hit) return hit.File;
                return of[0].File;
            }
            return null;
        }
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            Saved saved;
            lock (Lock) saved = new Saved { Entries = new(_entries!), Attempted = _attempted!.ToList() };
            var temp = MatchesFile + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(saved));
            File.Move(temp, MatchesFile, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static async Task<bool> DownloadArtAsync(IEnumerable<string> keys)
    {
        var jobs = new List<(string Url, string Path)>();
        lock (Lock)
            foreach (var key in keys)
            {
                if (!_entries!.TryGetValue(key, out var e)) continue;
                void Add(string kind, string? name)
                {
                    if (name is null || ArtFileOf(e, kind, name) is not null) return;
                    jobs.Add((ImageBase + Uri.EscapeDataString(name), Path.Combine(ArtDir, e.Id + "-" + kind + Path.GetExtension(name).ToLowerInvariant())));
                }
                Add("cover", e.Cover); Add("backdrop", e.Backdrop); Add("logo", e.Logo);
            }
        if (jobs.Count == 0) return false;
        Directory.CreateDirectory(ArtDir);
        var done = 0;
        using var limit = new SemaphoreSlim(4);
        await Task.WhenAll(jobs.Select(async job =>
        {
            await limit.WaitAsync();
            try
            {
                var bytes = await Http.GetByteArrayAsync(job.Url);
                var part = job.Path + ".part";
                await File.WriteAllBytesAsync(part, bytes);
                File.Move(part, job.Path, overwrite: true);
                var n = Interlocked.Increment(ref done);
                if (n % 20 == 0) Status = $"Baixando as imagens… {n}/{jobs.Count}";
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or UnauthorizedAccessException) { /* that picture: next time */ }
            finally { limit.Release(); }
        }));
        return done > 0;
    }
}
