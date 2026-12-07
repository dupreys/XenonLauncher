using System.IO;
using System.Windows.Threading;

namespace XenonLauncher.App;

// Automatic clean-up of the store picture cache. Navegar and Ofertas follow what Steam shows, so pictures of games that left the
// lists would pile up. The clean-up runs by itself: a little after start-up, after each refresh of the store and every few hours.
public partial class MainWindow
{
    private const long CacheLimitBytes = 200L * 1024 * 1024;   // above this, the oldest unused pictures go first
    private const long CacheTargetBytes = 150L * 1024 * 1024;
    private static readonly TimeSpan UnusedFor = TimeSpan.FromDays(1); // a picture not on any list and not used for a day is removed

    private readonly DispatcherTimer _cacheTimer = new() { Interval = TimeSpan.FromHours(3) };
    private DateTime _lastClean = DateTime.MinValue;
    private bool _cleaning;

    private void StartCacheCleanup()
    {
        _cacheTimer.Tick += (_, _) => _ = CleanStoreCacheAsync();
        _cacheTimer.Start();
        var first = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) }; // after the start-up downloads
        first.Tick += (_, _) => { first.Stop(); _ = CleanStoreCacheAsync(); };
        first.Start();
    }

    private async Task CleanStoreCacheAsync()
    {
        if (_cleaning || DateTime.UtcNow - _lastClean < TimeSpan.FromMinutes(10)) return;
        _cleaning = true;
        try
        {
            // What is on the lists now (the pictures to keep).
            var keepUrls = new HashSet<string>();
            var keepApps = new HashSet<string>();
            void Add(IEnumerable<SteamStore.StoreItem>? items)
            {
                if (items is null) return;
                foreach (var item in items)
                {
                    keepApps.Add(item.AppId);
                    if (item.ImageUrl is not null) keepUrls.Add(item.ImageUrl);
                    if (item.AltImage is not null) keepUrls.Add(item.AltImage);
                }
            }
            if (_featuredCache is { } featured)
            {
                var d = featured.Data;
                Add(d.Highlights); Add(d.Specials); Add(d.TopSellers); Add(d.NewReleases); Add(d.ComingSoon); Add(d.Popular); Add(d.Discounts);
            }
            Add(_wishCache?.Items ?? SteamStore.LoadWishlistCached());
            foreach (var app in keepApps.ToList())
                if (SteamStore.TryHeaderUrl(app, out var header) && header is not null) keepUrls.Add(header);

            if (keepUrls.Count == 0) return; // nothing loaded yet (or offline): never wipe the cache on a guess

            // Memory: pictures that are not on the lists any more.
            foreach (var key in _storeImages.Keys.ToList())
            {
                var url = key[(key.IndexOf('|') + 1)..];
                if (!keepUrls.Contains(url)) _storeImages.Remove(key);
            }

            // Disk (off the interface thread).
            var keepFiles = new HashSet<string>(keepUrls.Select(u => System.IO.Path.GetFileName(PictureCachePath(u))), StringComparer.OrdinalIgnoreCase);
            await Task.Run(() => PrunePictureFiles(keepFiles));
            SteamStore.PruneHeaders(keepApps);
            _lastClean = DateTime.UtcNow;
        }
        catch (Exception) { /* a clean-up must never disturb the launcher */ }
        finally { _cleaning = false; }
    }

    private static void PrunePictureFiles(HashSet<string> keepFiles)
    {
        if (!Directory.Exists(PictureCacheDir)) return;
        var now = DateTime.UtcNow;
        var others = new List<FileInfo>();
        long total = 0;
        foreach (var file in new DirectoryInfo(PictureCacheDir).EnumerateFiles("*.img"))
        {
            try
            {
                if (keepFiles.Contains(file.Name)) { file.LastWriteTimeUtc = now; total += file.Length; continue; }
                if (now - file.LastWriteTimeUtc > UnusedFor) { file.Delete(); continue; }
                others.Add(file);
                total += file.Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        // Too big even so: the oldest of the rest go first.
        if (total <= CacheLimitBytes) return;
        foreach (var file in others.OrderBy(f => f.LastWriteTimeUtc))
        {
            try { total -= file.Length; file.Delete(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            if (total <= CacheTargetBytes) break;
        }
    }
}
