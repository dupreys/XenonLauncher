using System.Net.Http;
using System.Text.Json;

namespace XenonLauncher.Core;

/// <summary>The trailer of a Steam game: a poster, a small video for the preview tile and the best video for the full screen.</summary>
public sealed record GameTrailer(string Name, string ThumbUrl, string PreviewUrl, string VideoUrl);

/// <summary>Reads the first movie of the game's Steam store page (the same page the screenshots come from). No API key needed.</summary>
public static class SteamTrailers
{
    public static async Task<GameTrailer?> FetchAsync(HttpClient http, string appId, CancellationToken ct = default)
    {
        if (appId.Length == 0 || !appId.All(char.IsDigit)) return null;
        try
        {
            var json = await http.GetStringAsync($"https://store.steampowered.com/api/appdetails?appids={appId}&l=english", ct);
            return Parse(json, appId);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return null; }
    }

    public static GameTrailer? Parse(string? json, string appId)
    {
        if (json is null) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty(appId, out var app) || !app.TryGetProperty("data", out var data) ||
                !data.TryGetProperty("movies", out var movies) || movies.ValueKind != JsonValueKind.Array) return null;
            foreach (var movie in movies.EnumerateArray())
            {
                if (!movie.TryGetProperty("mp4", out var mp4) || mp4.ValueKind != JsonValueKind.Object) continue; // only what the player can open (no streaming lists)
                var best = Text(mp4, "max") ?? Text(mp4, "480");
                var small = Text(mp4, "480") ?? best;
                var thumb = Text(movie, "thumbnail");
                if (best is null || small is null || thumb is null) continue;
                if (!SteamScreenshots.IsSteamImage(best) || !SteamScreenshots.IsSteamImage(small) || !SteamScreenshots.IsSteamImage(thumb)) continue;
                return new GameTrailer(Text(movie, "name") ?? "Trailer", thumb, small, best);
            }
        }
        catch (JsonException) { }
        return null;

        static string? Text(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }
}
