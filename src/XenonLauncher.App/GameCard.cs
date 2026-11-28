using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using XenonLauncher.Core;

namespace XenonLauncher.App;

/// <summary>View model of one game: its pictures load lazily and off the interface thread.</summary>
public sealed class GameCard : INotifyPropertyChanged
{
    private ImageSource? _cover;
    private ImageSource? _wide;
    private bool _coverRequested;
    private bool _wideRequested;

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
        var hadCover = _coverRequested;
        var hadWide = _wideRequested;
        Game = other;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TileOpacity)));
        if (coverChanged) { _coverRequested = false; if (hadCover) EnsureCoverLoaded(); }
        if (wideChanged) { _wideRequested = false; if (hadWide) EnsureWideLoaded(); }
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LastPlayedText)));
    }

    public void EnsureCoverLoaded()
    {
        if (_coverRequested || Game.CoverPath is null) return;
        _coverRequested = true;
        var path = Game.CoverPath;
        _ = Load(path, 360, image => { if (Game.CoverPath != path) return; _cover = image; Raise(nameof(Cover)); });
    }

    public void EnsureWideLoaded()
    {
        if (_wideRequested) return;
        var path = Game.BackdropPath ?? Game.CoverPath;
        if (path is null) return;
        _wideRequested = true;
        _ = Load(path, 1400, image => { if ((Game.BackdropPath ?? Game.CoverPath) != path) return; _wide = image; Raise(nameof(Wide)); });
    }

    private static async Task Load(string path, int width, Action<ImageSource> apply)
    {
        var image = await ImageLoader.LoadAsync(path, width);
        if (image is not null) apply(image);
    }

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

internal static class ImageLoader
{
    // A big library asks for hundreds of pictures at once: decode a few at a time so the interface stays free.
    private static readonly SemaphoreSlim Gate = new(Math.Clamp(Environment.ProcessorCount / 2, 2, 4));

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
