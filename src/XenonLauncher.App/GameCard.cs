using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media.Imaging;
using XenonLauncher.Core;
using XenonLauncher.Core.Settings;

namespace XenonLauncher.App;

/// <summary>View model of one game: its pictures load lazily and off the interface thread.</summary>
public sealed class GameCard : INotifyPropertyChanged
{
    private ImageSource? _cover;
    private ImageSource? _wide;
    private bool _coverRequested;
    private bool _wideRequested;
    private ImageSource? _thumb;
    private bool _thumbRequested;
    private bool _thumbWanted;
    private bool _coverWanted; // the list asked for the cover (even when the game had none yet): it loads when the file arrives
    private bool _wideWanted;

    public GameCard(Game game) => Game = game;

    public Game Game { get; private set; }

    public string Name => Game.Name;

    public string Key => GameSorter.Key(Game);

    public string SourceLabel => Game.Source switch
    {
        "Steam" => "Steam",
        "Epic" => "Epic Games Store",
        "GOG" => "GOG",
        "Manual" => "Adicionado por mim",
        var other => other,
    };

    public bool IsNotInstalled => Game.NotInstalled;

    /// <summary>Games of the account that are not installed here look dimmed.</summary>
    public double TileOpacity => Game.NotInstalled ? 0.55 : 1.0;

    public bool IsFavorite => App.Settings.Favorites.Contains(Key);

    public Visibility FavoriteVisibility => IsFavorite ? Visibility.Visible : Visibility.Collapsed;

    public ImageSource? Cover => _cover;

    /// <summary>Small picture for lists. Reading it starts the load itself, so a recycled list row never stays empty; it is kept on disk and in memory.</summary>
    public ImageSource? Thumb
    {
        get
        {
            if (_thumb is null) EnsureThumbLoaded();
            return _thumb;
        }
    }

    public void EnsureThumbLoaded()
    {
        _thumbWanted = true;
        if (_thumb is not null || _thumbRequested || Game.CoverPath is not { } path) return;
        if (ImageLoader.TryGetThumb(path, out var hit)) { _thumb = hit; return; } // already decoded (for example before a mode switch)
        _thumbRequested = true;
        _ = LoadThumb(path);
    }

    private async Task LoadThumb(string path)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var image = await ImageLoader.LoadThumbAsync(path);
            if (Game.CoverPath != path) { _thumbRequested = false; return; }
            if (image is not null) { _thumb = image; Raise(nameof(Thumb)); return; }
            await Task.Delay(400 * (attempt + 1));
        }
        _thumbRequested = false; // the next time the row is shown it tries again
    }

    /// <summary>Wide picture for the big card (the background, or the cover when the game has none).</summary>
    public ImageSource? Wide => _wide;

    public DateTimeOffset? LastPlayed => Game.LastPlayed;

    /// <summary>"24/11/2026" or "Nunca jogado".</summary>
    public string LastPlayedText => Game.LastPlayed is { } played && played.Year > 2000 ? played.LocalDateTime.ToString("dd/MM/yyyy") : "Nunca jogado";

    public string TimeText
    {
        get
        {
            var minutes = App.Settings.PlayRecords.TryGetValue(Key, out var record) ? record.Minutes : 0;
            return minutes <= 0 ? "" : minutes < 60 ? $"{minutes} min" : $"{minutes / 60.0:0.#} h";
        }
    }

    private string _achText = "";

    /// <summary>"12/50 conquistas" (empty until it is known), shown in the Conquistas list.</summary>
    public string AchText => _achText;

    public void SetAchievements(int unlocked, int total)
    {
        var text = total > 0 ? $"{unlocked}/{total} conquistas" : "Sem conquistas";
        if (text == _achText) return;
        _achText = text;
        Raise(nameof(AchText));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void RaiseFavorite()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsFavorite)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FavoriteVisibility)));
    }

    /// <summary>Takes new picture paths after a refresh; a picture already shown is loaded again from the new file.</summary>
    public void Update(Game other)
    {
        var coverChanged = other.CoverPath != Game.CoverPath;
        var wideChanged = (other.BackdropPath ?? other.CoverPath) != (Game.BackdropPath ?? Game.CoverPath);
        var hadCover = _coverWanted;
        var hadWide = _wideWanted;
        Game = other;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TileOpacity)));
        if (coverChanged)
        {
            _coverRequested = false;
            if (hadCover) EnsureCoverLoaded();
            _thumb = null;
            _thumbRequested = false;
            if (_thumbWanted) { EnsureThumbLoaded(); Raise(nameof(Thumb)); }
        }
        if (wideChanged) { _wideRequested = false; if (hadWide) EnsureWideLoaded(); }
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LastPlayedText)));
    }

    public void EnsureCoverLoaded()
    {
        _coverWanted = true;
        if (_coverRequested || Game.CoverPath is null) return;
        _coverRequested = true;
        var path = Game.CoverPath;
        _ = Load(path, 360, image => { if (Game.CoverPath != path) return; _cover = image; Raise(nameof(Cover)); },
            () => { if (Game.CoverPath == path) _coverRequested = false; }); // failed (file still being written): the next request tries again
    }

    public void EnsureWideLoaded()
    {
        _wideWanted = true;
        if (_wideRequested) return;
        var path = Game.BackdropPath ?? Game.CoverPath;
        if (path is null) return;
        _wideRequested = true;
        _ = Load(path, 1400, image => { if ((Game.BackdropPath ?? Game.CoverPath) != path) return; _wide = image; Raise(nameof(Wide)); },
            () => { if ((Game.BackdropPath ?? Game.CoverPath) == path) _wideRequested = false; });
    }

    private static async Task Load(string path, int width, Action<ImageSource> apply, Action failed)
    {
        // The file may still be half written when the art download just finished: try a few times before giving up.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var image = await ImageLoader.LoadAsync(path, width);
            if (image is not null) { apply(image); return; }
            await Task.Delay(400 * (attempt + 1));
        }
        failed();
    }

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

internal static class ImageLoader
{
    // A big library asks for hundreds of pictures at once: decode a few at a time so the interface stays free.
    private static readonly SemaphoreSlim Gate = new(Math.Clamp(Environment.ProcessorCount, 4, 8));

    // Decoded list pictures stay in memory for the whole run, so a switch between the modes does not load them again.
    private static readonly ConcurrentDictionary<string, ImageSource> ThumbMemory = new();
    private const int ThumbWidth = 108;

    /// <summary>Small pictures saved on disk (a few KB each): the next run reads these instead of decoding the big covers again.</summary>
    public static string ThumbDir => Path.Combine(SettingsStore.DefaultDirectory, "cache", "thumbs");

    public static bool TryGetThumb(string path, out ImageSource? image)
    {
        var found = ThumbMemory.TryGetValue(path, out var value);
        image = value;
        return found;
    }

    public static async Task<ImageSource?> LoadThumbAsync(string path)
    {
        await Gate.WaitAsync();
        try
        {
            var image = await Task.Run(() => ReadThumb(path));
            if (image is not null) ThumbMemory[path] = image;
            return image;
        }
        finally { Gate.Release(); }
    }

    private static ImageSource? ReadThumb(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return null;
            var name = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"{path.ToLowerInvariant()}|{info.LastWriteTimeUtc.Ticks}|{info.Length}"))) + ".jpg";
            var saved = Path.Combine(ThumbDir, name);
            if (File.Exists(saved) && Decode(saved, ThumbWidth) is { } fromDisk) return fromDisk;

            var image = Decode(path, ThumbWidth) as BitmapSource;
            if (image is null) return null;
            try
            {
                Directory.CreateDirectory(ThumbDir);
                var encoder = new JpegBitmapEncoder { QualityLevel = 88 };
                encoder.Frames.Add(BitmapFrame.Create(image));
                var temp = saved + ".tmp";
                using (var stream = File.Create(temp)) encoder.Save(stream);
                File.Move(temp, saved, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { /* only the saved copy is missing: the picture still shows */ }
            return image;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public static async Task<ImageSource?> LoadAsync(string path, int decodeWidth)
    {
        await Gate.WaitAsync();
        try { return await Task.Run(() => Decode(path, decodeWidth)); }
        finally { Gate.Release(); }
    }

    private static ImageSource? Decode(string path, int decodeWidth)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(path);
            bitmap.DecodePixelWidth = decodeWidth; // decode small: keeps the memory low for big libraries
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException or InvalidOperationException)
        {
            return null; // corrupt or half-written image: the tile shows the name instead
        }
    }
}
