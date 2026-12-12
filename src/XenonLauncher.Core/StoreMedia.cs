using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using XenonLauncher.Core.Apps;
using XenonLauncher.Core.Steam;

namespace XenonLauncher.Core;

/// <summary>The trailer of a game: a poster and a stream the full-screen player opens (HLS or DASH from Steam and Xbox, or a plain mp4).</summary>
public sealed record GameTrailer(string Name, string ThumbUrl, string VideoUrl);

/// <summary>What a store's page says about a game: text, pictures and a trailer.</summary>
public sealed record StoreRecord(string Source, string Id, string? Title, string? Developer, string? Description, IReadOnlyList<ArtImage> Shots, GameTrailer? Trailer)
{
    public bool HasContent => !string.IsNullOrWhiteSpace(Description) || Shots.Count > 0 || Trailer is not null;
}

/// <summary>
/// Description, screenshots and trailer for any game, after Scarlett's GameMetadata: the game is found by its exact name on Steam first; when it is
/// not there (Forza Horizon, Epic or GOG exclusives, games added by hand) the Xbox / Microsoft Store record is used, then GOG's. Steam and Xbox
/// give HLS streams (the old mp4 links are gone from Steam's answer), which the launcher's WebView2 player plays.
/// </summary>
public static class StoreMedia
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, StoreRecord?> Known = new();

    public static string Market(string language) => language.StartsWith("pt") ? "BR" : language.StartsWith("es") ? "ES" : "US";
    public static string Locale(string language) => language.StartsWith("pt") ? "pt-BR" : language.StartsWith("es") ? "es-ES" : "en-US";

    /// <summary>The record of the game, or null when no store has it (or nothing could be reached: that is asked again next time).</summary>
    public static async Task<StoreRecord?> FindAsync(HttpClient http, Game game, string language, CancellationToken ct = default)
    {
        var name = game.Name; // the name the person gave it; the program's own name is the second try
        var key = (game.Source == "Steam" ? "steam:" + game.Id : "name:" + StartApps.Normalize(name)) + "|" + language;
        if (Known.TryGetValue(key, out var known)) return known;
        var reached = false;
        StoreRecord? result = null;
        try
        {
            string? steamId = game.Source == "Steam" ? game.Id : null;
            if (steamId is null)
            {
                steamId = await Xcat.SteamIdAsync(http, name, game.OriginalName ?? game.Name, ct);
                reached = true;
            }
            if (steamId is not null)
            {
                var json = await Get(http, $"https://store.steampowered.com/api/appdetails?appids={steamId}&l={GameInfo.SteamLanguage(language)}", ct);
                reached |= json is not null;
                result = ParseSteam(json, steamId);
            }
            if (result is null && game.Source != "Steam")
            {
                var xbox = await XboxAsync(http, name, language, ct);
                reached |= xbox.Reached;
                result = xbox.Record;
                if (result is null)
                {
                    var gog = await GogAsync(http, name, game, ct);
                    reached |= gog.Reached;
                    result = gog.Record;
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { }
        if (reached || result is not null) Known[key] = result; // an unreachable network is not remembered as "not found"
        return result;
    }

    public static void ClearCache() => Known.Clear();

    private static class Xcat
    {
        public static async Task<string?> SteamIdAsync(HttpClient http, string name, string alt, CancellationToken ct)
        {
            var id = await SteamStoreSearch.FindAppIdAsync(http, name, ct);
            if (id is null && alt != name) id = await SteamStoreSearch.FindAppIdAsync(http, alt, ct);
            return id;
        }
    }

    private static async Task<string?> Get(HttpClient http, string url, CancellationToken ct)
    {
        try { return await http.GetStringAsync(url, ct); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return null; }
    }

    // ---- Steam ----------------------------------------------------------------------------------------------

    public static StoreRecord? ParseSteam(string? json, string appId)
    {
        if (json is null) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty(appId, out var app) || !app.TryGetProperty("success", out var ok) || ok.ValueKind != JsonValueKind.True ||
                !app.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object) return null;
            var shots = new List<ArtImage>();
            foreach (var shot in Items(data, "screenshots"))
            {
                var full = Str(shot, "path_full");
                var thumb = Str(shot, "path_thumbnail") ?? full;
                if (full is null || thumb is null || !SteamScreenshots.IsSteamImage(full) || !SteamScreenshots.IsSteamImage(thumb)) continue;
                shots.Add(new ArtImage(full, thumb, SteamScreenshots.Width, SteamScreenshots.Height));
            }
            GameTrailer? trailer = null;
            foreach (var movie in Items(data, "movies"))
            {
                // Steam's answer now carries HLS / DASH streams; the mp4 links (when there are any) are the last resort
                var url = Str(movie, "hls_h264") ?? Str(movie, "dash_h264") ?? Str(movie, "hls") ?? Str(movie, "dash")
                          ?? (movie.TryGetProperty("mp4", out var mp4) && mp4.ValueKind == JsonValueKind.Object ? Str(mp4, "max") ?? Str(mp4, "480") : null);
                var thumb = Str(movie, "thumbnail");
                if (url is null || !IsHttps(url)) continue;
                trailer = new GameTrailer(Str(movie, "name") ?? "Trailer", thumb is not null && IsHttps(thumb) ? thumb : "", url);
                break;
            }
            string? developer = data.TryGetProperty("developers", out var devs) && devs.ValueKind == JsonValueKind.Array
                ? string.Join(", ", devs.EnumerateArray().Select(d => d.GetString()).Where(d => !string.IsNullOrEmpty(d))) : null;
            return new StoreRecord("Steam", appId, Str(data, "name"), developer, GameInfo.CleanText(Str(data, "about_the_game")) ?? GameInfo.CleanText(Str(data, "short_description")), shots, trailer);
        }
        catch (JsonException) { return null; }
    }

    // ---- Xbox / Microsoft Store -----------------------------------------------------------------------------

    private static async Task<(StoreRecord? Record, bool Reached)> XboxAsync(HttpClient http, string name, string language, CancellationToken ct)
    {
        var url = $"https://storeedgefd.dsx.mp.microsoft.com/v9.0/search?market={Market(language)}&locale={Locale(language)}&query={Uri.EscapeDataString(name)}&deviceFamily=Windows.Desktop&mediaType=games";
        var search = await Get(http, url, ct);
        if (search is null) return (null, false);
        var id = ParseXboxSearch(search, name);
        if (id is null) return (null, true);
        var product = await Get(http, $"https://displaycatalog.mp.microsoft.com/v7.0/products?bigIds={id}&market={Market(language)}&languages={Locale(language)},en-US&MS-CV=DGU1mcuYo0WMMp+F.1", ct);
        return (ParseXbox(product), product is not null);
    }

    /// <summary>The product id whose title is the same as <paramref name="name"/> (ignoring case, accents and punctuation).</summary>
    public static string? ParseXboxSearch(string? json, string name)
    {
        if (json is null) return null;
        var wanted = StartApps.Normalize(name);
        if (wanted.Length == 0) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("Payload", out var payload) || !payload.TryGetProperty("SearchResults", out var results) || results.ValueKind != JsonValueKind.Array) return null;
            foreach (var r in results.EnumerateArray())
            {
                var title = Str(r, "Title");
                if (title is null || StartApps.Normalize(title) != wanted) continue;
                if (Str(r, "ProductId") is { Length: > 0 } id) return id;
            }
        }
        catch (JsonException) { }
        return null;
    }

    public static StoreRecord? ParseXbox(string? json)
    {
        if (json is null) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var products = Items(doc.RootElement, "Products").ToList();
            if (products.Count == 0 || Str(products[0], "ProductId") is not { } id) return null;
            var localized = Items(products[0], "LocalizedProperties").ToList();
            if (localized.Count == 0) return null;
            var lp = localized[0];
            var shots = new List<ArtImage>();
            foreach (var image in Items(lp, "Images"))
                if (Str(image, "ImagePurpose") == "Screenshot" && Str(image, "Uri") is { } uri && uri.StartsWith("//", StringComparison.Ordinal))
                    shots.Add(new ArtImage("https:" + uri + "?w=1920", "https:" + uri + "?w=640", 1920, 1080));
            GameTrailer? trailer = null;
            foreach (var video in Items(lp, "CMSVideos"))
            {
                var url = Str(video, "HLS") ?? Str(video, "DASH");
                if (url is null || !IsHttps(url)) continue;
                var still = video.TryGetProperty("PreviewImage", out var preview) ? Str(preview, "Uri") : null;
                trailer = new GameTrailer(Str(video, "Caption") ?? "Trailer", still is not null && still.StartsWith("//", StringComparison.Ordinal) ? "https:" + still + "?w=640" : "", url);
                break;
            }
            var text = (Str(lp, "ProductDescription") ?? Str(lp, "ShortDescription"))?.Trim();
            return new StoreRecord("Xbox", id, Str(lp, "ProductTitle"), Str(lp, "PublisherName") ?? Str(lp, "DeveloperName"), GameInfo.CleanText(text), shots, trailer);
        }
        catch (JsonException) { return null; }
    }

    // ---- GOG -------------------------------------------------------------------------------------------------

    private static async Task<(StoreRecord? Record, bool Reached)> GogAsync(HttpClient http, string name, Game game, CancellationToken ct)
    {
        var id = game.Source == "GOG" && game.Id.Length > 0 && game.Id.All(char.IsAsciiDigit) ? game.Id : null;
        var reached = false;
        if (id is null)
        {
            var search = await Get(http, $"https://catalog.gog.com/v1/catalog?limit=10&query=like:{Uri.EscapeDataString(name)}&order=desc:score&productType=in:game,pack", ct);
            reached = search is not null;
            id = ParseGogSearch(search, name);
            if (id is null) return (null, reached);
        }
        var product = await Get(http, $"https://api.gog.com/products/{id}?expand=description,screenshots", ct);
        return (ParseGog(product), reached || product is not null);
    }

    public static string? ParseGogSearch(string? json, string name)
    {
        if (json is null) return null;
        var wanted = StartApps.Normalize(name);
        if (wanted.Length == 0) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("products", out var products) || products.ValueKind != JsonValueKind.Array) return null;
            foreach (var p in products.EnumerateArray())
            {
                var title = Str(p, "title");
                if (title is null || StartApps.Normalize(title) != wanted) continue;
                if (p.TryGetProperty("id", out var id)) return id.ValueKind == JsonValueKind.String ? id.GetString() : id.GetRawText();
            }
        }
        catch (JsonException) { }
        return null;
    }

    public static StoreRecord? ParseGog(string? json)
    {
        if (json is null) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("id", out var idElement)) return null;
            var id = idElement.ValueKind == JsonValueKind.String ? idElement.GetString() ?? "" : idElement.GetRawText();
            string? text = null;
            if (root.TryGetProperty("description", out var d) && d.ValueKind == JsonValueKind.Object) text = GameInfo.CleanText(Str(d, "lead")) ?? GameInfo.CleanText(Str(d, "full"));
            var shots = new List<ArtImage>();
            foreach (var shot in Items(root, "screenshots"))
                if (Str(shot, "formatter_template_url") is { } template)
                    shots.Add(new ArtImage(GogImage(template, "ggvgl_2x"), GogImage(template, "ggvgm_2x"), 1920, 1080));
            // GOG's videos are YouTube or Wistia pages, not streams: none is kept
            return new StoreRecord("GOG", id, Str(root, "title"), null, text, shots, null);
        }
        catch (JsonException) { return null; }
    }

    private static string GogImage(string template, string formatter)
    {
        var url = template.Replace("{formatter}", formatter);
        if (url.StartsWith("//", StringComparison.Ordinal)) url = "https:" + url;
        return url.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? url[..^4] + ".jpg" : url;
    }

    // ---- JSON helpers ---------------------------------------------------------------------------------------

    private static bool IsHttps(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps;

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString() : null;

    private static IEnumerable<JsonElement> Items(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object).ToList() : Enumerable.Empty<JsonElement>();
}
