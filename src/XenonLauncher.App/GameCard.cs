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
    private ImageSource? _logo;
    private bool _logoRequested;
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
        "Manual" => XenonLauncher.Core.AppTexts.T("Adicionado por mim"),
        var other => other,
    };

    // ---- Cover without a picture: a gradient from the name and its first letter; store badge on every cover ----
    private Brush? _placeholder;

    public string Initial
    {
        get
        {
            foreach (var ch in Name) if (char.IsLetterOrDigit(ch)) return char.ToUpperInvariant(ch).ToString();
            return "?";
        }
    }

    public Brush PlaceholderBrush => _placeholder ??= MakePlaceholder(Name);

    private static Brush MakePlaceholder(string name)
    {
        var hash = 17;
        foreach (var ch in name) hash = unchecked(hash * 31 + ch);
        var hue = Math.Abs(hash % 360);
        var brush = new LinearGradientBrush(DominantColor.FromHsv(hue, 0.55, 0.62), DominantColor.FromHsv(hue + 28, 0.65, 0.24), 90);
        brush.Freeze();
        return brush;
    }

    private static readonly Brush SteamBadge = Frozen(Color.FromArgb(0xE6, 0x1B, 0x28, 0x38));
    private static readonly Brush EpicBadge = Frozen(Color.FromArgb(0xE6, 0x31, 0x31, 0x31));
    private static readonly Brush GogBadge = Frozen(Color.FromArgb(0xE6, 0x86, 0x32, 0x8A));

    private static Brush Frozen(Color color) { var brush = new SolidColorBrush(color); brush.Freeze(); return brush; }

    public string BadgeText => Game.Source switch { "Steam" => "STEAM", "Epic" => "EPIC", "GOG" => "GOG", _ => "" };

    public Visibility BadgeVisibility => BadgeText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public Brush BadgeBrush => Game.Source switch { "Steam" => SteamBadge, "Epic" => EpicBadge, "GOG" => GogBadge, _ => Brushes.Transparent };

    /// <summary>Games not installed here are dimmed with an overlay (an element opacity under 1 would make every tile draw off screen).</summary>
    public Visibility DimVisibility => Game.NotInstalled ? Visibility.Visible : Visibility.Collapsed;

    public bool IsNotInstalled => Game.NotInstalled;

    /// <summary>Games of the account that are not installed here look dimmed.</summary>
    public double TileOpacity => Game.NotInstalled ? 0.55 : 1.0;

    public bool IsFavorite => App.Settings.Favorites.Contains(Key);

    // ---- States shown on the tile: update available / paused by Quick Resume / running ----
    private bool _paused;
    private bool _open;

    public Visibility UpdateVisibility => !Game.NotInstalled && GameUpdates.Has(Game) ? Visibility.Visible : Visibility.Collapsed;

    public Visibility PausedVisibility => _paused ? Visibility.Visible : Visibility.Collapsed;

    public Visibility OpenVisibility => _open && !_paused ? Visibility.Visible : Visibility.Collapsed;

    public string UpdateText => XenonLauncher.Core.AppTexts.T("Atualização disponível");

    public string PendingText => XenonLauncher.Core.AppTexts.T("Atualização pendente");

    public string PausedText => XenonLauncher.Core.AppTexts.T("Pausado");

    public string OpenText => XenonLauncher.Core.AppTexts.T("Aberto");

    public bool IsPaused => _paused;

    public bool IsOpen => _open;

    /// <summary>An app's own icon as the cover (apps have no cover art).</summary>
    public void SetCover(ImageSource image) { _cover = image; _coverRequested = true; Raise(nameof(Cover)); Raise(nameof(SkeletonVisibility)); }

    public void RefreshUpdate() => Raise(nameof(UpdateVisibility));

    public void SetRunState(bool open, bool paused)
    {
        if (_open == open && _paused == paused) return;
        _open = open; _paused = paused;
        Raise(nameof(IsOpen)); Raise(nameof(IsPaused)); Raise(nameof(PausedVisibility)); Raise(nameof(OpenVisibility));
    }

    public Visibility FavoriteVisibility => IsFavorite ? Visibility.Visible : Visibility.Collapsed;

    public ImageSource? Cover => _cover;

    /// <summary>The cover exists but is still being read: the tile shows an animated skeleton instead of a blank area.</summary>
    public Visibility SkeletonVisibility => _cover is null && Game.CoverPath is not null ? Visibility.Visible : Visibility.Collapsed;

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

    /// <summary>The game's logo (SteamGridDB), shown instead of the title on the Home. Null while it loads or when the game has none.</summary>
    public ImageSource? Logo => _logo;

    private bool _logoFailed;

    /// <summary>The game has a logo file that is still being read: the Home waits for it instead of flashing the name in plain text first.</summary>
    public bool LogoPending => Game.LogoPath is not null && _logo is null && !_logoFailed;

    public void EnsureLogoLoaded()
    {
        if (_logoRequested || Game.LogoPath is null) return;
        _logoRequested = true;
        var path = Game.LogoPath;
        _ = Load(path, 900, image => { if (Game.LogoPath != path) return; _logo = image; _logoFailed = false; Raise(nameof(Logo)); },
            () => { if (Game.LogoPath == path) { _logoRequested = false; _logoFailed = true; Raise(nameof(Logo)); } }); // failed: the name takes its place
    }

    /// <summary>The game was just started: its last-played time changes on screen at once (no need to reopen the launcher).</summary>
    public void MarkPlayed()
    {
        Game = Game with { LastPlayed = DateTimeOffset.Now };
        Raise(nameof(LastPlayed));
        Raise(nameof(LastPlayedText));
    }

    public DateTimeOffset? LastPlayed => Game.LastPlayed;

    /// <summary>"24/11/2026" or "Nunca jogado".</summary>
    public string LastPlayedText => Game.LastPlayed is { } played && played.Year > 2000 ? played.LocalDateTime.ToString(XenonLauncher.Core.Loc.Language == "en" ? "MM/dd/yyyy" : "dd/MM/yyyy") : XenonLauncher.Core.AppTexts.T("Nunca jogado");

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

    private string _achCard = "";

    /// <summary>"12 de 50 (24%)", "N/D" (the game has no achievements or the store has none to read) or empty while it is being read.</summary>
    public string AchCard => _achCard;

    /// <summary>The game has no achievement list to read (GOG, added by hand...).</summary>
    public void SetAchievementsUnavailable(string text = "N/D")
    {
        if (_achCard == text) return;
        _achCard = text;
        Raise(nameof(AchCard));
    }

    public void SetAchievements(int unlocked, int total)
    {
        var card = total > 0 ? $"{unlocked} de {total}" + (unlocked > 0 ? $" ({unlocked * 100 / total}%)" : "") : "N/D";
        if (card != _achCard) { _achCard = card; Raise(nameof(AchCard)); }
        var text = XenonLauncher.Core.AppTexts.T(total > 0 ? $"{unlocked}/{total} conquistas" : "Sem conquistas");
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
        var logoChanged = other.LogoPath != Game.LogoPath;
        // A refresh that started before the game was launched must not bring the old "last played" back.
        if (Game.LastPlayed is { } mine && (other.LastPlayed is not { } theirs || theirs < mine)) other = other with { LastPlayed = mine };
        Game = other;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LastPlayed)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TileOpacity)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DimVisibility)));
        if (coverChanged)
        {
            _coverRequested = false;
            Raise(nameof(SkeletonVisibility));
            if (hadCover) EnsureCoverLoaded();
            _thumb = null;
            _thumbRequested = false;
            if (_thumbWanted) { EnsureThumbLoaded(); Raise(nameof(Thumb)); }
        }
        if (logoChanged) { _logo = null; _logoRequested = false; _logoFailed = false; Raise(nameof(Logo)); }
        if (wideChanged) { _wideRequested = false; if (hadWide) EnsureWideLoaded(); }
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LastPlayedText)));
    }

    public void EnsureCoverLoaded()
    {
        _coverWanted = true;
        if (_coverRequested || Game.CoverPath is null) return;
        _coverRequested = true;
        var path = Game.CoverPath;
        _ = Load(path, path.Contains("_square", StringComparison.OrdinalIgnoreCase) ? 520 : 360, image => { if (Game.CoverPath != path) return; _cover = image; Raise(nameof(Cover)); Raise(nameof(SkeletonVisibility)); },
            () => { if (Game.CoverPath == path) _coverRequested = false; }); // failed (file still being written): the next request tries again
    }

    // About what the screen shows of a wide wallpaper (a little past the screen width): sharper than that is wasted memory and decode time,
    // and a 3000 px picture per game made the garbage collector pause while moving through the games.
    private static readonly int WideDecodeWidth = (int)3000;

    public void EnsureWideLoaded()
    {
        _wideWanted = true;
        if (_wideRequested) return;
        var path = Game.BackdropPath ?? Game.CoverPath;
        if (path is null) return;
        _wideRequested = true;
        _ = Load(path, path.Contains("_hero3840", StringComparison.OrdinalIgnoreCase) ? WideDecodeWidth : 1600, image => { if ((Game.BackdropPath ?? Game.CoverPath) != path) return; _wide = image; Raise(nameof(Wide)); },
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
