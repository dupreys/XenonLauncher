using System.IO;
using System.Net.Http;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using XenonLauncher.Core.Settings;

namespace XenonLauncher.App;

/// <summary>Small pictures of the Steam store and of the friends for the desktop pages: disk cache first (the same folder the full-screen mode uses), then the web.</summary>
internal static class StorePictures
{
    private static readonly SemaphoreSlim Slots = new(12);
    private static readonly Dictionary<string, ImageSource> Memory = new();
    private static readonly object Lock = new();

    private static string Dir => Path.Combine(SettingsStore.DefaultDirectory, "cache", "store-img");

    private static string FileFor(string url) =>
        Path.Combine(Dir, Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(url))) + ".img");

    /// <summary>The picture (decoded to <paramref name="width"/> pixels), or null on any failure.</summary>
    public static async Task<ImageSource?> FetchAsync(string? url, int width)
    {
        if (string.IsNullOrEmpty(url)) return null;
        var key = $"{width}|{url}";
        lock (Lock) { if (Memory.TryGetValue(key, out var cached)) return cached; }
        try
        {
            var file = FileFor(url);
            byte[]? bytes = null;
            if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromDays(14))
            {
                try { bytes = await File.ReadAllBytesAsync(file); File.SetLastWriteTimeUtc(file, DateTime.UtcNow); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            if (bytes is null)
            {
                await Slots.WaitAsync();
                try
                {
                    for (var attempt = 0; attempt < 2 && bytes is null; attempt++)
                    {
                        try
                        {
                            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(attempt == 0 ? 6 : 12)); // a second, longer try before giving up
                            bytes = await LibraryService.Web.GetByteArrayAsync(url, limit.Token);
                        }
                        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException) { }
                    }
                }
                finally { Slots.Release(); }
                if (bytes is null) return null;
                try
                {
                    Directory.CreateDirectory(Dir);
                    await File.WriteAllBytesAsync(file, bytes);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }

            var data = bytes;
            var image = await Task.Run<ImageSource?>(() =>
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.StreamSource = new MemoryStream(data);
                b.DecodePixelWidth = width;
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.EndInit();
                b.Freeze();
                return b;
            });
            if (image is not null)
                lock (Lock)
                {
                    if (Memory.Count >= 400) foreach (var old in Memory.Keys.Take(200).ToList()) Memory.Remove(old);
                    Memory[key] = image;
                }
            return image;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or NotSupportedException or IOException or InvalidOperationException or ArgumentException or FileFormatException)
        {
            return null;
        }
    }
}
