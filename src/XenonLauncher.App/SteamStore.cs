using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using XenonLauncher.Core.Steam;

namespace XenonLauncher.App;

/// <summary>
/// What the Loja and Amigos pages show, straight from Steam's public web endpoints.
/// Everything here is best-effort: a network or format problem gives an empty result, never a crash.
/// </summary>
internal static class SteamStore
{
    private const string Store = "https://store.steampowered.com";
    private const string Api = "https://api.steampowered.com";
    private const string Cdn = "https://cdn.cloudflare.steamstatic.com/steam/apps";

    public sealed record StoreItem(string AppId, string Name, int Discount, string? Final, string? Original, string? Headline, string? ImageUrl, long Added = 0);

    public sealed record Featured(List<StoreItem> Highlights, List<StoreItem> Specials, List<StoreItem> TopSellers, List<StoreItem> NewReleases, List<StoreItem> ComingSoon);

    public sealed record FriendData(string SteamId, string Name, string? Avatar, string? GameId, string? GameName, long LastLogoff, int PersonaState = 0);

    public sealed record ActivityData(string FriendName, string? Avatar, string AppId, string GameName, int Minutes);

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
        var first = GetTextAsync(http, $"{Store}/api/featured/?cc=br&l=portuguese", limit.Token, ct);
        var second = GetTextAsync(http, $"{Store}/api/featuredcategories?cc=br&l=portuguese", limit.Token, ct);
        var featured = await first;
        var categories = await second;
        var data = ParseFeatured(featured, categories);
        if (data.Highlights.Count + data.Specials.Count + data.TopSellers.Count > 0)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(CacheFile)!);
                await File.WriteAllTextAsync(CacheFile, JsonSerializer.Serialize(new[] { featured ?? "", categories ?? "" }), CancellationToken.None);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return data;
    }

    /// <summary>What the last successful visit saw (so the page can open at once while the new data comes).</summary>
    public static Featured? LoadCached(TimeSpan maxAge)
    {
        try
        {
            if (!File.Exists(CacheFile) || DateTime.UtcNow - File.GetLastWriteTimeUtc(CacheFile) > maxAge) return null;
            var parts = JsonSerializer.Deserialize<string[]>(File.ReadAllText(CacheFile));
            if (parts is not { Length: 2 }) return null;
            var data = ParseFeatured(parts[0], parts[1]);
            return data.Highlights.Count + data.Specials.Count + data.TopSellers.Count > 0 ? data : null;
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

    private static Featured ParseFeatured(string? featuredJson, string? categoriesJson)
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

        return new Featured(highlights, specials, top, news, soon);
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
        if (cents == 0) return "Grátis";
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
                context = new { language = "portuguese", country_code = "BR" },
                data_request = new { include_basic_info = false },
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
                    if (el.TryGetProperty("is_free", out var free) && free.ValueKind == JsonValueKind.True) final = "Grátis";
                    if (el.TryGetProperty("best_purchase_option", out var bp) && bp.ValueKind == JsonValueKind.Object)
                    {
                        string? S(string k) => bp.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                        final = S("formatted_final_price") ?? final;
                        pct = bp.TryGetProperty("discount_pct", out var dp) && dp.TryGetInt32(out var dpv) ? dpv : 0;
                        if (pct > 0) original = S("formatted_original_price");
                    }
                    var added = ids.FirstOrDefault(i => i.Id == appId.ToString()).Added;
                    result.Add(new StoreItem(appId.ToString(), name!.Trim(), pct, final, original, null, null, added));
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
                    friends.Add(new FriendData(id, Str("personaname") ?? "Amigo", Str("avatarmedium") ?? Str("avatar"), Str("gameid"), Str("gameextrainfo"), last,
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
        using var gate = new SemaphoreSlim(5);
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
                    if (!string.IsNullOrWhiteSpace(name) && minutes > 0) list.Add(new ActivityData(friend.Name, friend.Avatar, appId.ToString(), name, minutes));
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
        return all.Take(20).ToList();
    }
}
