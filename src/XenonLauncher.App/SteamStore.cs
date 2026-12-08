using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using XenonLauncher.Core;
using XenonLauncher.Core.Steam;

namespace XenonLauncher.App;

/// <summary>
/// What the Loja and Amigos pages show, straight from Steam's public web endpoints.
/// Everything here is best-effort: a network or format problem gives an empty result, never a crash.
/// </summary>
internal static class SteamStore
{
    /// <summary>Steam's language name for the language chosen in the launcher; prices stay in the Brazilian store.</summary>
    private static string Lang => GameInfo.SteamLanguage(Loc.Language);

    private static string Cc => "br";

    /// <summary>Forgets the saved store pages, wishlist and friends (they hold texts in the old language).</summary>
    public static void ClearTextCaches()
    {
        foreach (var file in new[] { CacheFile, WishFile, FriendsFile })
        {
            try { if (File.Exists(file)) File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private const string Store = "https://store.steampowered.com";
    private const string Api = "https://api.steampowered.com";
    private const string Cdn = "https://cdn.cloudflare.steamstatic.com/steam/apps";

    public sealed record StoreItem(string AppId, string Name, int Discount, string? Final, string? Original, string? Headline, string? ImageUrl, long Added = 0, string? AltImage = null);

    public sealed record Featured(List<StoreItem> Highlights, List<StoreItem> Specials, List<StoreItem> TopSellers, List<StoreItem> NewReleases, List<StoreItem> ComingSoon, List<StoreItem>? Popular = null, List<StoreItem>? Discounts = null);

    public sealed record FriendData(string SteamId, string Name, string? Avatar, string? GameId, string? GameName, long LastLogoff, int PersonaState = 0);

    public sealed record ActivityData(string FriendName, string? Avatar, string AppId, string GameName, int Minutes, string? SteamId = null);

    // ---- The store page picture (header) of each game -----------------------------------------------------------------------
    // The Steam store page shows the game's "header" picture at the top right. Its exact address (it can sit under a hashed folder)
    // comes from the store data of the game. It is asked once per game and kept on disk.

    private static ConcurrentDictionary<string, string>? _headers;
    private static int _unsavedHeaders;
    private static readonly SemaphoreSlim DetailSlots = new(6);
    private static string HeadersFile => Path.Combine(XenonLauncher.Core.Settings.SettingsStore.DefaultDirectory, "cache", "header-urls.json");

    private static ConcurrentDictionary<string, string> Headers()
    {
        if (_headers is not null) return _headers;
        try
        {
            if (File.Exists(HeadersFile) && JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(HeadersFile)) is { } saved)
                return _headers = new ConcurrentDictionary<string, string>(saved);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return _headers = new ConcurrentDictionary<string, string>();
    }

    public static void SaveHeaders()
    {
        try
        {
            if (_headers is null || _headers.IsEmpty) return;
            Directory.CreateDirectory(Path.GetDirectoryName(HeadersFile)!);
            File.WriteAllText(HeadersFile, JsonSerializer.Serialize(_headers.Take(4000).ToDictionary(k => k.Key, k => k.Value)));
            _unsavedHeaders = 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The address of the store-page picture of a game (null when Steam gives none).</summary>
    public static async Task<string?> HeaderUrlAsync(HttpClient http, string appId)
    {
        var map = Headers();
        if (map.TryGetValue(appId, out var known)) return known;
        await DetailSlots.WaitAsync();
        try
        {
            if (map.TryGetValue(appId, out known)) return known;
            var found = await AppDetailsImageAsync(http, appId);
            if (found is null) return null;
            map[appId] = found;
            if (Interlocked.Increment(ref _unsavedHeaders) >= 6) SaveHeaders();
            return found;
        }
        finally { DetailSlots.Release(); }
    }

    public static bool TryHeaderUrl(string appId, out string? url)
    {
        var found = Headers().TryGetValue(appId, out var u);
        url = u;
        return found;
    }

    /// <summary>Forgets the addresses of games that are no longer on any list (only when the file has grown a lot).</summary>
    public static void PruneHeaders(HashSet<string> keepApps)
    {
        var map = Headers();
        if (map.Count < 600) return;
        foreach (var key in map.Keys.Where(k => !keepApps.Contains(k)).ToList()) map.TryRemove(key, out _);
        SaveHeaders();
    }

    private static string WishFile => Path.Combine(XenonLauncher.Core.Settings.SettingsStore.DefaultDirectory, "cache", "wishlist.json");

    /// <summary>The wishlist of the last visit (any age), so the tab opens at once while the new one is fetched.</summary>
    public static List<StoreItem>? LoadWishlistCached()
    {
        try
        {
            if (!File.Exists(WishFile)) return null;
            return JsonSerializer.Deserialize<List<StoreItem>>(File.ReadAllText(WishFile));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public sealed record FriendsDisk(List<FriendData> Friends, List<ActivityData> Activity);

    private static string FriendsFile => Path.Combine(XenonLauncher.Core.Settings.SettingsStore.DefaultDirectory, "cache", "friends.json");

    /// <summary>The friends of the last visit (any age), so the page opens at once while the new list is fetched.</summary>
    public static FriendsDisk? LoadFriendsCached()
    {
        try { return File.Exists(FriendsFile) ? JsonSerializer.Deserialize<FriendsDisk>(File.ReadAllText(FriendsFile)) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public static void SaveFriendsCached(FriendsDisk data)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FriendsFile)!);
            File.WriteAllText(FriendsFile, JsonSerializer.Serialize(data));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static void SaveWishlistCached(List<StoreItem> list)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(WishFile)!);
            File.WriteAllText(WishFile, JsonSerializer.Serialize(list));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>True when the address of the game is already known (no request needed).</summary>
    public static bool HasHeaderUrl(string appId) => Headers().ContainsKey(appId);

    /// <summary>Last resort for a picture: the store page data of one game (its header address, whatever path it lives under).</summary>
    public static async Task<string?> AppDetailsImageAsync(HttpClient http, string appId)
    {
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            var json = await http.GetStringAsync($"{Store}/api/appdetails?appids={Uri.EscapeDataString(appId)}&filters=basic&cc={Cc}&l={Lang}", limit.Token);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty(appId, out var entry) && entry.TryGetProperty("data", out var data)
                && data.TryGetProperty("header_image", out var h) && h.ValueKind == JsonValueKind.String) return h.GetString();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException) { }
        return null;
    }

    private const string AssetBase = "https://shared.akamai.steamstatic.com/store_item_assets/";

    /// <summary>The real header picture of a store item (from IStoreBrowseService assets). Null when the item has none.</summary>
    private static string? AssetFrom(JsonElement item, string appId)
    {
        try
        {
            if (!item.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Object) return null;
            if (!assets.TryGetProperty("asset_url_format", out var f) || f.ValueKind != JsonValueKind.String) return null;
            string? file = null;
            foreach (var key in new[] { "header", "main_capsule", "small_capsule", "library_capsule", "hero_capsule", "page_background" })
                if (assets.TryGetProperty(key, out var h) && h.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(h.GetString())) { file = h.GetString(); break; }
            if (string.IsNullOrEmpty(file)) return null;
            var tokens = 0;
            var path = Regex.Replace(f.GetString() ?? "", "\\$\\{[^}]*\\}|%[A-Za-z_]+%", _ => ++tokens == 1 ? appId : file);
            return path.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? path : AssetBase + path.TrimStart('/');
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { return null; }
    }

    /// <summary>One request for the real pictures of many games (appid -> header URL), so cards never depend on guessing file names.</summary>
    public static async Task<Dictionary<string, string>> ResolveAssetsAsync(HttpClient http, IEnumerable<string> appIds, CancellationToken ct = default)
    {
        var map = new Dictionary<string, string>();
        foreach (var batch in appIds.Distinct().Where(i => long.TryParse(i, out _)).Chunk(60))
        {
            try
            {
                var input = JsonSerializer.Serialize(new
                {
                    ids = batch.Select(b => new { appid = long.Parse(b) }).ToArray(),
                    context = new { language = Lang, country_code = Cc.ToUpperInvariant() },
                    data_request = new { include_basic_info = false, include_assets = true },
                });
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(TimeSpan.FromSeconds(8));
                var json = await http.GetStringAsync($"{Api}/IStoreBrowseService/GetItems/v1/?input_json={Uri.EscapeDataString(input)}", limit.Token);
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("response", out var r) || !r.TryGetProperty("store_items", out var items) || items.ValueKind != JsonValueKind.Array) continue;
                foreach (var el in items.EnumerateArray())
                    if (el.TryGetProperty("appid", out var a) && a.TryGetInt64(out var id) && AssetFrom(el, id.ToString()) is { } url) map[id.ToString()] = url;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException or FormatException)
            {
                if (ct.IsCancellationRequested) throw;
            }
        }
        return map;
    }

    public static string HeaderUrl(string appId) => $"{Cdn}/{appId}/header.jpg";
    public static string CapsuleUrl(string appId) => $"{Cdn}/{appId}/capsule_616x353.jpg";
    public static string AkamaiHeaderUrl(string appId) => $"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{appId}/header.jpg";
    public static string CoverUrl(string appId) => $"{Cdn}/{appId}/library_600x900.jpg";

    // ---- Loja ----------------------------------------------------------------------------------------------------

    private static string CacheFile => Path.Combine(XenonLauncher.Core.Settings.SettingsStore.DefaultDirectory, "cache", "store.json");

    /// <summary>Both store requests run at the same time, with a time limit. The answer is kept on disk so the next opening is instant.</summary>
    public static async Task<Featured> FetchFeaturedAsync(HttpClient http, CancellationToken ct = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        var first = GetTextAsync(http, $"{Store}/api/featured/?cc={Cc}&l={Lang}", limit.Token, ct);
        var second = GetTextAsync(http, $"{Store}/api/featuredcategories?cc={Cc}&l={Lang}", limit.Token, ct);
        var third = GetTextAsync(http, SearchUrl(popularNew: true), limit.Token, ct);
        var fourth = GetTextAsync(http, SearchUrl(popularNew: false), limit.Token, ct);
        var featured = await first;
        var categories = await second;
        var popular = await third;
        var discounts = await fourth;
        var data = ParseFeatured(featured, categories, popular, discounts);

        // The sharp header of each game on the two search lists (the same pictures the wishlist uses). Asked once for the whole page.
        Dictionary<string, string>? assetMap = null;
        try
        {
            using var assetLimit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            assetLimit.CancelAfter(TimeSpan.FromSeconds(10));
            assetMap = await ResolveAssetsAsync(http, (data.Popular ?? new()).Concat(data.Discounts ?? new()).Select(i => i.AppId), assetLimit.Token);
            if (assetMap.Count > 0) data = ParseFeatured(featured, categories, popular, discounts, assetMap);
        }
        catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException) { if (ct.IsCancellationRequested) throw; }

        if (data.Highlights.Count + data.Specials.Count + data.TopSellers.Count + (data.Popular?.Count ?? 0) > 0)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(CacheFile)!);
                await File.WriteAllTextAsync(CacheFile, JsonSerializer.Serialize(new[] { featured ?? "", categories ?? "", popular ?? "", discounts ?? "", JsonSerializer.Serialize(assetMap ?? new Dictionary<string, string>()) }), CancellationToken.None);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return data;
    }

    /// <summary>The store search (the same lists as the Steam site): popular new releases for Navegar, games on sale for Ofertas.</summary>
    private static string SearchUrl(bool popularNew) => popularNew
        ? $"{Store}/search/results/?query&start=0&count=48&sort_by=Released_DESC&filter=popularnew&os=win&infinite=1&cc={Cc}&l={Lang}"
        : $"{Store}/search/results/?query&start=0&count=48&specials=1&os=win&infinite=1&cc={Cc}&l={Lang}";

    /// <summary>The lines of a store search answer (JSON with the result rows as HTML).</summary>
    private static List<StoreItem> ParseSearch(string? json)
    {
        var list = new List<StoreItem>();
        if (string.IsNullOrWhiteSpace(json)) return list;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("results_html", out var htmlEl)) return list;
            var html = htmlEl.GetString() ?? "";
            // Each result is one <a ... data-ds-appid="ID" ... class="search_result_row ..."> ... </a>; the id is in the tag itself.
            foreach (Match anchor in Regex.Matches(html, "(<a\\b[^>]*search_result_row[^>]*>)(.*?)</a>", RegexOptions.Singleline))
            {
                var tag = anchor.Groups[1].Value;
                var row = anchor.Groups[2].Value;
                var id = Regex.Match(tag, "data-ds-appid=\"(\\d+)");
                var title = Regex.Match(row, "<span class=\"title\">(.*?)</span>", RegexOptions.Singleline);
                if (!id.Success || !title.Success) continue;
                var appId = id.Groups[1].Value;
                if (list.Any(i => i.AppId == appId)) continue;
                var name = WebUtility.HtmlDecode(title.Groups[1].Value).Trim();
                if (name.Length == 0) continue;
                var pctMatch = Regex.Match(row, "discount_pct\">\\s*-?(\\d+)%");
                if (!pctMatch.Success) pctMatch = Regex.Match(tag + row, "data-discount=\"(\\d+)\"");
                var pct = pctMatch.Success ? int.Parse(pctMatch.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
                string? Clean(string pattern)
                {
                    var m = Regex.Match(row, pattern, RegexOptions.Singleline);
                    if (!m.Success) return null;
                    var text = WebUtility.HtmlDecode(Regex.Replace(m.Groups[1].Value, "<.*?>", "")).Trim();
                    return text.Length == 0 ? null : text;
                }
                var final = Clean("discount_final_price[^>]*>(.*?)</div>");
                var original = pct > 0 ? Clean("discount_original_price[^>]*>(.*?)</div>") : null;
                // the picture the store itself shows for this result (new games keep it under a hashed path), in a bigger size
                // The search only shows a tiny capsule (120 or 231 px wide). The sharp header of the same game sits in the same folder.
                var image = Regex.Match(row, "<img[^>]*\\ssrc=\"([^\"]+)\"");
                var twice = Regex.Match(row, "srcset=\"[^\"]*?(\\S+)\\s+2x");
                string? capsule = twice.Success ? WebUtility.HtmlDecode(twice.Groups[1].Value) : image.Success ? WebUtility.HtmlDecode(image.Groups[1].Value) : null;
                var header = capsule is null ? null : Regex.Replace(capsule, "capsule_[A-Za-z0-9_]+(?=\\.jpg)", "header");
                list.Add(new StoreItem(appId, name, pct, final, original, null, header ?? capsule, AltImage: capsule));
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException) { }
        return list;
    }

    /// <summary>What the last successful visit saw (so the page can open at once while the new data comes).</summary>
    public static Featured? LoadCached(TimeSpan maxAge)
    {
        try
        {
            if (!File.Exists(CacheFile) || DateTime.UtcNow - File.GetLastWriteTimeUtc(CacheFile) > maxAge) return null;
            var parts = JsonSerializer.Deserialize<string[]>(File.ReadAllText(CacheFile));
            if (parts is not { Length: 2 or 4 or 5 }) return null;
            Dictionary<string, string>? map = null;
            if (parts.Length == 5) { try { map = JsonSerializer.Deserialize<Dictionary<string, string>>(parts[4]); } catch (JsonException) { } }
            var data = ParseFeatured(parts[0], parts[1], parts.Length >= 4 ? parts[2] : null, parts.Length >= 4 ? parts[3] : null, map);
            return data.Highlights.Count + data.Specials.Count + data.TopSellers.Count + (data.Popular?.Count ?? 0) > 0 ? data : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private static async Task<string?> GetTextAsync(HttpClient http, string url, CancellationToken limit, CancellationToken user)
    {
        try { return await http.GetStringAsync(url, limit); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            if (user.IsCancellationRequested) throw;
            return null;
        }
    }

    private static Featured ParseFeatured(string? featuredJson, string? categoriesJson, string? popularJson = null, string? discountsJson = null, Dictionary<string, string>? assets = null)
    {
        var highlights = new List<StoreItem>();
        var specials = new List<StoreItem>();
        var top = new List<StoreItem>();
        var news = new List<StoreItem>();
        var soon = new List<StoreItem>();
        try
        {
            if (!string.IsNullOrWhiteSpace(featuredJson))
            {
                using var doc = JsonDocument.Parse(featuredJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                    foreach (var name in new[] { "large_capsules", "featured_win" })
                    {
                        if (!doc.RootElement.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array) continue;
                        foreach (var el in arr.EnumerateArray())
                            if (ParseItem(el) is { } item && highlights.All(h => h.AppId != item.AppId)) highlights.Add(item);
                        if (highlights.Count >= 4) break;
                    }
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { }

        try
        {
            if (!string.IsNullOrWhiteSpace(categoriesJson))
            {
                using var doc = JsonDocument.Parse(categoriesJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                    foreach (var prop in doc.RootElement.EnumerateObject())
                    {
                        if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                        if (!prop.Value.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.String) continue;
                        if (!prop.Value.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) continue;
                        var target = idEl.GetString() switch
                        {
                            "cat_specials" => specials,
                            "cat_top_sellers" or "cat_topsellers" => top,
                            "cat_new_releases" or "cat_newreleases" => news,
                            "cat_coming_soon" or "cat_comingsoon" => soon,
                            _ => null,
                        };
                        if (target is null) continue;
                        foreach (var el in items.EnumerateArray())
                            if (ParseItem(el) is { } item && target.All(t => t.AppId != item.AppId)) target.Add(item);
                    }
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { }

        List<StoreItem> Sharp(List<StoreItem> list) => assets is null ? list
            : list.Select(i => assets.TryGetValue(i.AppId, out var url) ? i with { ImageUrl = url, AltImage = i.AltImage ?? i.ImageUrl } : i).ToList();
        return new Featured(highlights, specials, top, news, soon, Sharp(ParseSearch(popularJson)), Sharp(ParseSearch(discountsJson)));
    }

    private static StoreItem? ParseItem(JsonElement el)
    {
        if (el.ValueKind != JsonValueKind.Object) return null;
        if (!el.TryGetProperty("id", out var idEl) || !idEl.TryGetInt64(out var id)) return null;
        var name = el.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
        if (string.IsNullOrWhiteSpace(name)) return null;
        var pct = el.TryGetProperty("discount_percent", out var d) && d.TryGetInt32(out var dv) ? dv : 0;
        long? final = el.TryGetProperty("final_price", out var f) && f.TryGetInt64(out var fv) ? fv : null;
        long? original = el.TryGetProperty("original_price", out var o) && o.TryGetInt64(out var ov) ? ov : null;
        var currency = el.TryGetProperty("currency", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : "BRL";
        string? Str(string key) => el.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        return new StoreItem(id.ToString(), name!.Trim(), pct, FormatPrice(final, currency), pct > 0 ? FormatPrice(original, currency) : null,
            Str("headline"), Str("large_capsule_image") ?? Str("header_image") ?? Str("small_capsule_image"));
    }

    private static string? FormatPrice(long? cents, string? currency)
    {
        if (cents is null) return null;
        if (cents == 0) return AppTexts.T("Grátis");
        var value = cents.Value / 100m;
        return currency is null or "BRL"
            ? "R$ " + value.ToString("N2", new CultureInfo("pt-BR"))
            : value.ToString("N2", CultureInfo.InvariantCulture) + " " + currency;
    }

    /// <summary>The wishlist of a Steam account. Returns null when Steam refused (private wishlist).</summary>
    public static async Task<List<StoreItem>?> FetchWishlistAsync(HttpClient http, string steamId, CancellationToken ct = default)
    {
        var ids = new List<(string Id, long Added)>();
        using (var response = await http.GetAsync($"{Api}/IWishlistService/GetWishlist/v1/?steamid={Uri.EscapeDataString(steamId)}", ct))
        {
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return null;
            if (!response.IsSuccessStatusCode) throw new HttpRequestException("wishlist");
            try
            {
                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                if (doc.RootElement.TryGetProperty("response", out var r) && r.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
                    foreach (var el in items.EnumerateArray())
                        if (el.TryGetProperty("appid", out var a) && a.TryGetInt64(out var appId))
                            ids.Add((appId.ToString(), el.TryGetProperty("date_added", out var d) && d.TryGetInt64(out var dv) ? dv : 0));
            }
            catch (JsonException) { }
        }
        if (ids.Count == 0) return new List<StoreItem>();

        var result = new List<StoreItem>();
        foreach (var batch in ids.OrderByDescending(i => i.Added).Chunk(80))
        {
            var input = JsonSerializer.Serialize(new
            {
                ids = batch.Select(b => new { appid = long.Parse(b.Id) }).ToArray(),
                context = new { language = Lang, country_code = Cc.ToUpperInvariant() },
                data_request = new { include_basic_info = false, include_assets = true },
            });
            try
            {
                var json = await http.GetStringAsync($"{Api}/IStoreBrowseService/GetItems/v1/?input_json={Uri.EscapeDataString(input)}", ct);
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("response", out var r) || !r.TryGetProperty("store_items", out var items) || items.ValueKind != JsonValueKind.Array) continue;
                foreach (var el in items.EnumerateArray())
                {
                    if (!el.TryGetProperty("appid", out var a) || !a.TryGetInt64(out var appId)) continue;
                    var name = el.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    var pct = 0; string? final = null, original = null;
                    if (el.TryGetProperty("is_free", out var free) && free.ValueKind == JsonValueKind.True) final = AppTexts.T("Grátis");
                    if (el.TryGetProperty("best_purchase_option", out var bp) && bp.ValueKind == JsonValueKind.Object)
                    {
                        string? S(string k) => bp.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                        final = S("formatted_final_price") ?? final;
                        pct = bp.TryGetProperty("discount_pct", out var dp) && dp.TryGetInt32(out var dpv) ? dpv : 0;
                        if (pct > 0) original = S("formatted_original_price");
                    }
                    var added = ids.FirstOrDefault(i => i.Id == appId.ToString()).Added;
                    result.Add(new StoreItem(appId.ToString(), name!.Trim(), pct, final, original, null, AssetFrom(el, appId.ToString()), added));
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { if (ct.IsCancellationRequested) throw; }
        }
        return result.OrderByDescending(i => i.Added).ToList();
    }

    // ---- Amigos ----------------------------------------------------------------------------------------------------

    /// <summary>All friends with their current game. Throws <see cref="UnauthorizedAccessException"/> for a bad key or a private friends list.</summary>
    public static async Task<List<FriendData>> FetchFriendsAsync(HttpClient http, string apiKey, string steamId, CancellationToken ct = default)
    {
        var key = Uri.EscapeDataString(apiKey.Trim());
        using var response = await http.GetAsync($"{Api}/ISteamUser/GetFriendList/v1/?key={key}&steamid={steamId}&relationship=friend", ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new UnauthorizedAccessException();
        response.EnsureSuccessStatusCode();
        var ids = SteamFriends.ParseFriendIds(await response.Content.ReadAsStringAsync(ct));

        var friends = new List<FriendData>();
        foreach (var batch in ids.Chunk(100))
        {
            var json = await http.GetStringAsync($"{Api}/ISteamUser/GetPlayerSummaries/v2/?key={key}&steamids={string.Join(',', batch)}", ct);
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("response", out var r) ||
                    !r.TryGetProperty("players", out var players) || players.ValueKind != JsonValueKind.Array) continue;
                foreach (var p in players.EnumerateArray())
                {
                    string? Str(string name) => p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                    var id = Str("steamid");
                    if (id is null) continue;
                    var last = p.TryGetProperty("lastlogoff", out var l) && l.TryGetInt64(out var seconds) ? seconds : 0;
                    friends.Add(new FriendData(id, Str("personaname") ?? AppTexts.T("Amigo"), Str("avatarmedium") ?? Str("avatar"), Str("gameid"), Str("gameextrainfo"), last,
                        p.TryGetProperty("personastate", out var state) && state.TryGetInt32(out var stateValue) ? stateValue : 0));
                }
            }
            catch (JsonException) { }
        }
        return friends;
    }

    /// <summary>What the most recently active friends played in the last two weeks.</summary>
    public static async Task<List<ActivityData>> FetchActivityAsync(HttpClient http, string apiKey, IReadOnlyList<FriendData> friends, CancellationToken ct = default)
    {
        var key = Uri.EscapeDataString(apiKey.Trim());
        using var gate = new SemaphoreSlim(10);
        var tasks = friends.Select(async friend =>
        {
            await gate.WaitAsync(ct);
            try
            {
                var json = await http.GetStringAsync($"{Api}/IPlayerService/GetRecentlyPlayedGames/v1/?key={key}&steamid={friend.SteamId}&count=2", ct);
                var list = new List<ActivityData>();
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("response", out var r) ||
                    !r.TryGetProperty("games", out var games) || games.ValueKind != JsonValueKind.Array) return list;
                foreach (var g in games.EnumerateArray())
                {
                    if (!g.TryGetProperty("appid", out var id) || !id.TryGetInt64(out var appId)) continue;
                    var name = g.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                    var minutes = g.TryGetProperty("playtime_2weeks", out var m) && m.TryGetInt32(out var mins) ? mins : 0;
                    if (!string.IsNullOrWhiteSpace(name) && minutes > 0) list.Add(new ActivityData(friend.Name, friend.Avatar, appId.ToString(), name, minutes, friend.SteamId));
                }
                return list;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                return new List<ActivityData>();
            }
            finally { gate.Release(); }
        }).ToList();

        var all = new List<ActivityData>();
        foreach (var list in await Task.WhenAll(tasks)) all.AddRange(list);
        return all.Take(100).ToList();
    }
}
