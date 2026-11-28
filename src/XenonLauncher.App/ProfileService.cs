using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using XenonLauncher.Core.Settings;
using XenonLauncher.Core.Steam;

namespace XenonLauncher.App;

internal sealed record ProfileInfo(string Name, string Subtitle, string? SteamId, string? AvatarPath, string? WallpaperPath);

/// <summary>Steam name, photo and profile wallpaper. Everything comes from public data; no sign-in is requested.</summary>
internal static class ProfileService
{
    private static readonly HttpClient Http = CreateHttp();
    private static string Dir => Path.Combine(SettingsStore.DefaultDirectory, "profile");
    private static string AvatarFile => Path.Combine(Dir, "avatar.jpg");
    private static string WallpaperFile => Path.Combine(Dir, "wallpaper.jpg");

    private static HttpClient CreateHttp()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 XenonLauncher/0.1");
        return client;
    }

    /// <summary>What is known without the internet: the account of the Steam client and the pictures saved before.</summary>
    public static ProfileInfo ReadLocal()
    {
        string name = Environment.UserName;
        string? id = null, steamAvatar = null;
        try
        {
            var steam = SteamLocator.FindSteamPath();
            if (steam is not null && SteamLoginUsers.ReadMostRecent(steam) is { } account)
            {
                name = account.PersonaName;
                id = account.SteamId64;
                var local = Path.Combine(steam, "config", "avatarcache", account.SteamId64 + ".png");
                if (File.Exists(local)) steamAvatar = local;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        var avatar = File.Exists(AvatarFile) ? AvatarFile : steamAvatar;
        var wallpaper = File.Exists(WallpaperFile) ? WallpaperFile : null;
        return new ProfileInfo(name, id is null ? "Conta deste computador" : "Steam", id, avatar, wallpaper);
    }

    /// <summary>Downloads the photo and the profile background of the Steam profile (a private profile keeps the local data).</summary>
    public static async Task<ProfileInfo> RefreshOnlineAsync(ProfileInfo current)
    {
        if (current.SteamId is not { } id) return current;
        var name = current.Name;
        var avatar = current.AvatarPath;
        var wallpaper = current.WallpaperPath;
        try
        {
            Directory.CreateDirectory(Dir);
            if (await SteamProfile.FetchAsync(Http, id) is { } account)
            {
                if (!string.IsNullOrWhiteSpace(account.PersonaName)) name = account.PersonaName;
                if (account.AvatarUrl is { } url && await Download(url, AvatarFile)) avatar = AvatarFile;
            }

            var html = await Http.GetStringAsync($"https://steamcommunity.com/profiles/{id}/");
            var match = Regex.Match(html, @"has_profile_background[^>]*background-image:\s*url\(\s*['""]?(?<u>https://[^'""\)\s]+)", RegexOptions.IgnoreCase);
            if (match.Success && !match.Groups["u"].Value.EndsWith(".webm", StringComparison.OrdinalIgnoreCase)
                && await Download(match.Groups["u"].Value, WallpaperFile)) wallpaper = WallpaperFile;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException) { }
        return current with { Name = name, AvatarPath = avatar, WallpaperPath = wallpaper };
    }

    private static async Task<bool> Download(string url, string file)
    {
        try
        {
            var bytes = await Http.GetByteArrayAsync(url);
            if (bytes.Length < 500) return false;
            var temp = file + ".tmp";
            await File.WriteAllBytesAsync(temp, bytes);
            File.Move(temp, file, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException) { return false; }
    }
}
