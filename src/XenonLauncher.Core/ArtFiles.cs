namespace XenonLauncher.Core;

/// <summary>
/// One listing of the art cache folder, shared by every lookup. Looking for "stem.*" with Directory.EnumerateFiles reads the whole folder
/// each time; with ~900 games and several pictures each, a library refresh scanned it tens of thousands of times and froze the window for seconds.
/// The listing is redone only when the folder changed (its last-write time moves when a file is added or removed).
/// </summary>
internal static class ArtFiles
{
    private static readonly object Gate = new();
    private static string? _dir;
    private static DateTime _stamp;
    private static Dictionary<string, List<string>> _byStem = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Files named "stem.something" in the folder (stem has no dots: the art names are made of letters, digits and underscores).</summary>
    public static IReadOnlyList<string> Find(string dir, string stem)
    {
        lock (Gate)
        {
            try
            {
                if (!Directory.Exists(dir)) return Array.Empty<string>();
                var stamp = Directory.GetLastWriteTimeUtc(dir);
                if (!string.Equals(_dir, dir, StringComparison.OrdinalIgnoreCase) || stamp != _stamp) Rebuild(dir, stamp);
                return _byStem.TryGetValue(stem, out var list) ? list : Array.Empty<string>();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
        }
    }

    /// <summary>A file was just written or removed by the launcher itself: list again on the next lookup.</summary>
    public static void Invalidate()
    {
        lock (Gate) _stamp = DateTime.MinValue;
    }

    private static void Rebuild(string dir, DateTime stamp)
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(dir))
        {
            var name = Path.GetFileName(file);
            var dot = name.IndexOf('.');
            if (dot <= 0) continue;
            var stem = name[..dot];
            if (!map.TryGetValue(stem, out var list)) map[stem] = list = new List<string>(2);
            list.Add(file);
        }
        _byStem = map;
        _dir = dir;
        _stamp = stamp;
    }
}
