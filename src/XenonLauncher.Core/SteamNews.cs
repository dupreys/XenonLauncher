using System.Collections.Concurrent;
using System.Net.Http;
using System.Text.Json;
using XenonLauncher.Core.Apps;
using XenonLauncher.Core.Steam;

namespace XenonLauncher.Core;

/// <summary>One post of the Steam news of a game (patch notes, announcements).</summary>
public sealed record SteamNewsItem(string Title, DateTime Date);

/// <summary>The latest updates of a game, from the public news feed of Steam (no key needed). Games of other stores are found on Steam by name.</summary>
public static class SteamNews
{
    private static readonly ConcurrentDictionary<string, IReadOnlyList<SteamNewsItem>> Known = new();

    public static async Task<IReadOnlyList<SteamNewsItem>> FindAsync(HttpClient http, Game game, int count = 4, CancellationToken ct = default)
    {
        var key = game.Source == "Steam" ? "steam:" + game.Id : "name:" + StartApps.Normalize(game.Name);
        if (Known.TryGetValue(key, out var known)) return known;
        var reached = false;
        IReadOnlyList<SteamNewsItem> items = Array.Empty<SteamNewsItem>();
        try
        {
            var id = game.Source == "Steam" ? game.Id : await SteamStoreSearch.FindAppIdAsync(http, game.Name, ct);
            if (id is null && game.Source != "Steam" && game.OriginalName is { Length: > 0 } alt && alt != game.Name)
                id = await SteamStoreSearch.FindAppIdAsync(http, alt, ct);
            if (id is not null)
            {
                // The official announcements first (they are the patch notes); if the game has none, any post.
                var url = $"https://api.steampowered.com/ISteamNews/GetNewsForApp/v2/?appid={id}&count={count}&maxlength=1";
                var json = await Get(http, url + "&feeds=steam_community_announcements", ct);
                reached |= json is not null;
                items = Parse(json, count);
                if (items.Count == 0)
                {
                    json = await Get(http, url, ct);
                    reached |= json is not null;
                    items = Parse(json, count);
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { }
        if (reached || items.Count > 0) Known[key] = items;
        return items;
    }

    private static async Task<string?> Get(HttpClient http, string url, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync(url, ct);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(ct) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return null; }
    }

    private static IReadOnlyList<SteamNewsItem> Parse(string? json, int count)
    {
        var list = new List<SteamNewsItem>();
        if (json is null) return list;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("appnews", out var news) || !news.TryGetProperty("newsitems", out var posts)) return list;
            foreach (var post in posts.EnumerateArray())
            {
                var title = post.TryGetProperty("title", out var t) ? t.GetString() : null;
                if (string.IsNullOrWhiteSpace(title)) continue;
                var date = post.TryGetProperty("date", out var d) && d.TryGetInt64(out var unix) ? DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime : DateTime.MinValue;
                list.Add(new SteamNewsItem(title.Trim(), date));
                if (list.Count >= count) break;
            }
        }
        catch (JsonException) { }
        return list;
    }
}
