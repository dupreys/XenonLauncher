using System.Net.Http.Headers;
using System.Text.Json;
using XenonLauncher.Core.Steam;

namespace XenonLauncher.Core;

public enum ArtKind { Cover, Background, Logo }

public sealed record ArtImage(string Url, string ThumbUrl, int Width, int Height);

/// <summary>
/// Community artwork from SteamGridDB (https://www.steamgriddb.com). Needs the user's own free API key
/// (steamgriddb.com → Preferences → API). Steam games are matched by app id, others by name.
/// </summary>
public static class SteamGridDb
{
    private const string Api = "https://www.steamgriddb.com/api/v2";

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, List<int>> Resolved = new();

    public static async Task<int?> FindGameIdAsync(HttpClient http, string apiKey, Game game, CancellationToken ct = default) =>
        (await FindGameIdsAsync(http, apiKey, game, ct)).Cast<int?>().FirstOrDefault();

    /// <summary>
    /// The SteamGridDB games that may be this one, best first. A game added by hand has two names: the one the person typed (or edited, "Forza Horizon 6")
    /// and the one taken from the program ("BFH™"); both are searched, the typed one first, and a result only counts when its title really is that game.
    /// More than one id can come back (SteamGridDB has "EmulationStation" and "EmulationStation (Program)"), so the caller tries them in order until
    /// one has the kind of picture it needs.
    /// </summary>
    public static async Task<IReadOnlyList<int>> FindGameIdsAsync(HttpClient http, string apiKey, Game game, CancellationToken ct = default)
    {
        var ids = new List<int>();
        if (game.Source == SteamProvider.ProviderName)
        {
            var json = await GetAsync(http, apiKey, $"{Api}/games/steam/{game.Id}", ct);
            if (ParseGameId(json) is { } id) ids.Add(id);
        }

        var names = new List<string>();
        foreach (var n in new[] { game.Name, game.OriginalName })
            if (!string.IsNullOrWhiteSpace(n) && !names.Contains(n, StringComparer.OrdinalIgnoreCase)) names.Add(n);

        foreach (var name in names)
        {
            var memory = game.Source + "|" + name;
            if (Resolved.TryGetValue(memory, out var known) && known is { Count: > 0 }) { foreach (var k in known) if (!ids.Contains(k)) ids.Add(k); continue; }

            // Names typed by hand or taken from an .exe rarely match SteamGridDB letter for letter ("ForzaHorizon6", "Forza Horizon 6 - Premium Edition"):
            // several spellings are tried.
            var hits = new List<int>();
            List<(int Id, string Name)>? firstResults = null;
            foreach (var candidate in NameCandidates(name))
            {
                var found = ParseSearchResults(await GetAsync(http, apiKey, $"{Api}/search/autocomplete/{Uri.EscapeDataString(candidate)}", ct));
                firstResults ??= found;
                foreach (var hit in PickMatches(found, candidate)) if (!hits.Contains(hit)) hits.Add(hit);
            }
            if (hits.Count == 0 && firstResults is { Count: > 0 } && PickMatch(firstResults, name) is { } loose) hits.Add(loose);
            if (hits.Count > 0) Resolved[memory] = hits;
            foreach (var h in hits) if (!ids.Contains(h)) ids.Add(h);
        }
        return ids;
    }

    /// <summary>Asks each candidate game in turn and returns the pictures of the first one that has any (and its id).</summary>
    public static async Task<(int? Id, IReadOnlyList<ArtImage> Images)> FirstWithImagesAsync(HttpClient http, string apiKey, Game game,
        Func<int, CancellationToken, Task<IReadOnlyList<ArtImage>>> list, CancellationToken ct = default)
    {
        var ids = await FindGameIdsAsync(http, apiKey, game, ct);
        foreach (var id in ids)
        {
            var images = await list(id, ct);
            if (images.Count > 0) return (id, images);
        }
        return (ids.Count > 0 ? ids[0] : null, Array.Empty<ArtImage>());
    }

    private static readonly System.Text.RegularExpressions.Regex Edition = new(
        @"\b(deluxe|premium|ultimate|standard|definitive|complete|gold|goty|game of the year|digital|collector'?s|anniversary|remastered|enhanced|edition|bundle|early access|demo|beta)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>The name as typed, then cleaner spellings of it (words split, no brackets or trademarks, no edition words, no subtitle).</summary>
    public static IReadOnlyList<string> NameCandidates(string name)
    {
        var list = new List<string>();
        void Add(string? value)
        {
            value = System.Text.RegularExpressions.Regex.Replace(value ?? "", @"\s+", " ").Trim(' ', '-', ':', '_', '.');
            if (value.Length >= 2 && !list.Contains(value, StringComparer.OrdinalIgnoreCase)) list.Add(value);
        }
        Add(name);
        var clean = System.Text.RegularExpressions.Regex.Replace(name, @"[™®©]|\([^)]*\)|\[[^\]]*\]", " ");
        clean = clean.Replace('_', ' ').Replace('.', ' ');
        // ForzaHorizon6 -> Forza Horizon 6
        var spaced = System.Text.RegularExpressions.Regex.Replace(clean, @"(?<=[a-z])(?=[A-Z])|(?<=[A-Za-z])(?=\d)|(?<=\d)(?=[A-Za-z])", " ");
        Add(clean);
        Add(spaced);
        foreach (var form in new[] { clean, spaced }.ToArray())
        {
            var noEdition = Edition.Replace(form, " ");
            Add(noEdition);
            var cut = noEdition.Split(new[] { " - ", " – ", ": " }, StringSplitOptions.None)[0];
            Add(cut);
        }
        return list;
    }

    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var decomposed = text.Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder();
        foreach (var c in decomposed)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    private static List<string> Words(string text) =>
        System.Text.RegularExpressions.Regex.Matches(text.ToLowerInvariant(), @"[\p{L}]+|\d+").Select(m => m.Value).ToList();

    /// <summary>The result whose title is the wanted name; else one with the same numbers and most of the same words.</summary>
    public static int? PickMatch(IReadOnlyList<(int Id, string Name)> results, string wanted)
    {
        var key = Normalize(wanted);
        if (key.Length == 0) return null;
        foreach (var r in results) if (Normalize(r.Name) == key) return r.Id;

        var wantedWords = Words(wanted);
        var wantedNumbers = wantedWords.Where(w => char.IsDigit(w[0])).OrderBy(w => w).ToList();
        foreach (var r in results)
        {
            var words = Words(r.Name);
            var numbers = words.Where(w => char.IsDigit(w[0])).OrderBy(w => w).ToList();
            if (!numbers.SequenceEqual(wantedNumbers)) continue; // "Forza Horizon 5" is not "Forza Horizon 6"
            var shared = wantedWords.Count(w => words.Contains(w));
            var total = Math.Max(wantedWords.Count, words.Count);
            if (total > 0 && shared * 2 >= total + 1 && shared >= Math.Min(2, wantedWords.Count)) return r.Id;
        }
        return null;
    }

    /// <summary>Every result whose title is exactly the wanted name (several games can share it), then <see cref="PickMatch"/>'s looser choice.</summary>
    public static IEnumerable<int> PickMatches(IReadOnlyList<(int Id, string Name)> results, string wanted)
    {
        var key = Normalize(wanted);
        if (key.Length == 0) yield break;
        var exact = results.Where(r => Normalize(r.Name) == key).Select(r => r.Id).ToList();
        foreach (var id in exact) yield return id;
        if (exact.Count == 0 && PickMatch(results, wanted) is { } loose) yield return loose;
    }

    public static List<(int Id, string Name)> ParseSearchResults(string? json)
    {
        var list = new List<(int, string)>();
        if (json is null) return list;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("data", out var d) || d.ValueKind != JsonValueKind.Array) return list;
            foreach (var item in d.EnumerateArray())
                if (item.TryGetProperty("id", out var id) && id.TryGetInt32(out var n))
                    list.Add((n, item.TryGetProperty("name", out var nm) && nm.ValueKind == JsonValueKind.String ? nm.GetString() ?? "" : ""));
        }
        catch (JsonException) { }
        return list;
    }

    public static async Task<IReadOnlyList<ArtImage>> GetImagesAsync(HttpClient http, string apiKey, int gameId, ArtKind kind,
                                                                     CancellationToken ct = default)
    {
        var url = kind switch
        {
            ArtKind.Cover => $"{Api}/grids/game/{gameId}?dimensions=600x900,342x482,660x930",
            ArtKind.Background => $"{Api}/heroes/game/{gameId}",
            _ => $"{Api}/logos/game/{gameId}",
        };
        return ParseImages(await GetAsync(http, apiKey, url, ct));
    }

    /// <summary>Square covers (1024x1024 and 512x512), still pictures only, best rated first: the tiles of the full-screen mode are square.</summary>
    public static async Task<IReadOnlyList<ArtImage>> GetSquareCoversAsync(HttpClient http, string apiKey, int gameId, CancellationToken ct = default)
    {
        var squares = ParseImages(await GetAsync(http, apiKey, $"{Api}/grids/game/{gameId}?dimensions=1024x1024,512x512&types=static", ct));
        if (squares.Count > 0) return squares;
        // none still square ones: the animated squares, then any cover (the tile crops it to fill the square)
        squares = ParseImages(await GetAsync(http, apiKey, $"{Api}/grids/game/{gameId}?dimensions=1024x1024,512x512", ct));
        return squares.Count > 0 ? squares : ParseImages(await GetAsync(http, apiKey, $"{Api}/grids/game/{gameId}?types=static", ct));
    }

    /// <summary>The widest "heroes" of SteamGridDB (3840x1240, the best wallpaper size they have), still pictures only, best rated first.</summary>
    public static async Task<IReadOnlyList<ArtImage>> GetWideHeroesAsync(HttpClient http, string apiKey, int gameId, CancellationToken ct = default)
    {
        var wide = ParseImages(await GetAsync(http, apiKey, $"{Api}/heroes/game/{gameId}?dimensions=3840x1240&types=static", ct));
        if (wide.Count > 0) return wide;
        // no 3840x1240 one: the other hero sizes (1920x620, 1600x650), still pictures first, the widest first
        var any = ParseImages(await GetAsync(http, apiKey, $"{Api}/heroes/game/{gameId}?types=static", ct));
        if (any.Count == 0) any = ParseImages(await GetAsync(http, apiKey, $"{Api}/heroes/game/{gameId}", ct));
        return any.OrderByDescending(i => i.Width).ToList();
    }

    /// <summary>Logos that read well on a dark screen (official or white ones), still pictures only, best rated first.</summary>
    public static async Task<IReadOnlyList<ArtImage>> GetLogosAsync(HttpClient http, string apiKey, int gameId, CancellationToken ct = default) =>
        ParseImages(await GetAsync(http, apiKey, $"{Api}/logos/game/{gameId}?styles=official,white&types=static", ct));

    /// <summary>Throws <see cref="UnauthorizedAccessException"/> for a wrong key; returns null for "not found".</summary>
    private static async Task<string?> GetAsync(HttpClient http, string apiKey, string url, CancellationToken ct)
    {
        // Pictures only: no adult, joke or flashing (epilepsy) art, whatever the other filters of the call
        if (url.Contains("/grids/") || url.Contains("/heroes/") || url.Contains("/logos/") || url.Contains("/icons/"))
            url += (url.Contains('?') ? "&" : "?") + "nsfw=false&humor=false&epilepsy=false";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
            throw new UnauthorizedAccessException("SteamGridDB rejected the API key.");
        return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(ct) : null;
    }

    public static int? ParseGameId(string? json)
    {
        if (json is null) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object &&
                   d.TryGetProperty("id", out var id) && id.TryGetInt32(out var n) ? n : null;
        }
        catch (JsonException) { return null; }
    }

    public static int? ParseFirstSearchId(string? json)
    {
        if (json is null) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("data", out var d) || d.ValueKind != JsonValueKind.Array) return null;
            foreach (var item in d.EnumerateArray())
                if (item.TryGetProperty("id", out var id) && id.TryGetInt32(out var n)) return n;
            return null;
        }
        catch (JsonException) { return null; }
    }

    private static bool Flag(JsonElement item, string name) => item.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    public static IReadOnlyList<ArtImage> ParseImages(string? json)
    {
        var list = new List<ArtImage>();
        if (json is null) return list;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("data", out var d) || d.ValueKind != JsonValueKind.Array) return list;
            foreach (var item in d.EnumerateArray())
            {
                var url = item.TryGetProperty("url", out var u) ? u.GetString() : null;
                if (string.IsNullOrEmpty(url)) continue;
                // safety net in case a call goes without the filters: blurred art, adult, joke and flashing ones are never used
                if (item.TryGetProperty("style", out var style) && style.ValueKind == JsonValueKind.String && style.GetString() == "blurred") continue;
                if (Flag(item, "nsfw") || Flag(item, "humor") || Flag(item, "epilepsy")) continue;
                var thumb = item.TryGetProperty("thumb", out var t) ? t.GetString() : null;
                var w = item.TryGetProperty("width", out var wi) && wi.TryGetInt32(out var wv) ? wv : 0;
                var h = item.TryGetProperty("height", out var hi) && hi.TryGetInt32(out var hv) ? hv : 0;
                list.Add(new ArtImage(url, string.IsNullOrEmpty(thumb) ? url : thumb, w, h));
            }
        }
        catch (JsonException) { }
        return list;
    }
}
