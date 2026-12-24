using System.IO;
using System.Windows.Media.Imaging;

namespace XenonLauncher.App;

/// <summary>
/// Keeps the pictures folder (covers and wallpapers) light. SteamGridDB and the stores serve 3840 px wallpapers and 1024 px covers as heavy PNGs; the screen
/// never shows more than ~2500 px, so each picture is cut down to that size (covers to 1024 px on the long side, wallpapers to 2560 px wide) and JPEGs are
/// saved again at quality 85. The file keeps its name and extension (so nothing that points to it breaks) and is replaced only when the new one is clearly
/// smaller. What was already looked at is written in a small list, so the next run only reads the new files.
/// </summary>
internal static class ArtSlimmer
{
    private const int MaxLong = 1024, MaxWide = 2560, Quality = 85;
    private static int _running;

    public static void RunSoon(string dir, int delayMs = 0)
    {
        if (Interlocked.Exchange(ref _running, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            try
            {
                if (delayMs > 0) await Task.Delay(delayMs);
                Slim(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException or ArgumentException) { }
            finally { Interlocked.Exchange(ref _running, 0); }
        });
    }

    private static void Slim(string dir)
    {
        if (!Directory.Exists(dir)) return;
        var listFile = Path.Combine(dir, ".slim.txt");
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try { if (File.Exists(listFile)) foreach (var line in File.ReadAllLines(listFile)) done.Add(line); } catch (IOException) { }

        var added = new List<string>();
        foreach (var file in Directory.EnumerateFiles(dir))
        {
            var name = Path.GetFileName(file);
            var ext = Path.GetExtension(name).ToLowerInvariant();
            if (ext is not (".jpg" or ".jpeg" or ".png")) continue;
            if (name.Contains("logo", StringComparison.OrdinalIgnoreCase)) continue; // logos are small and keep their transparency
            FileInfo info;
            try { info = new FileInfo(file); } catch (IOException) { continue; }
            if (DateTime.UtcNow - info.LastWriteTimeUtc < TimeSpan.FromSeconds(15)) continue; // still being written
            var mark = $"{name}|{info.Length}";
            if (done.Contains(mark)) continue;

            var after = Process(file, ext, info.Length);
            added.Add(after is null ? mark : $"{name}|{after}");
            Thread.Sleep(15); // gentle: this is housekeeping, never in the way of the interface
        }
        if (added.Count == 0) return;
        try { File.AppendAllLines(listFile, added); } catch (IOException) { }
    }

    /// <summary>Returns the new size of the file when it was replaced, null when it stayed as it was.</summary>
    private static long? Process(string file, string ext, long length)
    {
        try
        {
            int ow, oh;
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.None).Frames[0];
                ow = frame.PixelWidth; oh = frame.PixelHeight;
            }
            if (ow <= 0 || oh <= 0) return null;

            var wide = ow >= oh * 1.6;
            var tw = ow; var th = oh;
            if (wide && ow > MaxWide) { tw = MaxWide; th = (int)Math.Round(oh * (double)MaxWide / ow); }
            else if (!wide && Math.Max(ow, oh) > MaxLong)
            {
                var scale = (double)MaxLong / Math.Max(ow, oh);
                tw = Math.Max(1, (int)Math.Round(ow * scale)); th = Math.Max(1, (int)Math.Round(oh * scale));
            }
            var resize = tw != ow;
            var isJpeg = ext is ".jpg" or ".jpeg";
            if (!resize && !(isJpeg && length > 400 * 1024) && !(!isJpeg && length > 1500 * 1024)) return null;

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(file);
            if (resize) { bitmap.DecodePixelWidth = tw; bitmap.DecodePixelHeight = th; }
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bitmap.EndInit();
            bitmap.Freeze();

            BitmapEncoder encoder = isJpeg ? new JpegBitmapEncoder { QualityLevel = Quality } : new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            var temp = file + ".slim";
            using (var output = File.Create(temp)) encoder.Save(output);
            var size = new FileInfo(temp).Length;
            if (size > length * 0.9) { File.Delete(temp); return null; } // not worth it
            File.Move(temp, file, true);
            return size;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException or UriFormatException or ArgumentException)
        {
            try { File.Delete(file + ".slim"); } catch (IOException) { }
            return null; // in use, or not a picture WPF reads: stays as it is
        }
    }
}
