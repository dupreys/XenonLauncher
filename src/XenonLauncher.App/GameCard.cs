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
        "Emulator" => Game.PlatformName ?? "Emulador",
        "EmulatorFolder" => Game.EmulatorName ?? "", // a console folder: how many games it holds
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
    private static readonly Brush EmuBadge = Frozen(Color.FromArgb(0xE6, 0x2B, 0x3A, 0x55));
    private static readonly Brush GogBadge = Frozen(Color.FromArgb(0xE6, 0x86, 0x32, 0x8A));

    private static Brush Frozen(Color color) { var brush = new SolidColorBrush(color); brush.Freeze(); return brush; }

    public string BadgeText => Game.Source switch { "Steam" => "STEAM", "Epic" => "EPIC", "GOG" => "GOG", "Emulator" => Game.PlatformShort ?? "", _ => "" };

    public Visibility BadgeVisibility => BadgeText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public Brush BadgeBrush => Game.Source switch { "Steam" => SteamBadge, "Epic" => EpicBadge, "GOG" => GogBadge, "Emulator" => EmuBadge, _ => Brushes.Transparent };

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

    private ImageSource? _portrait;
    private bool _portraitRequested;

    /// <summary>The tall cover (Galeria look); the usual cover while it has none.</summary>
    public ImageSource? Portrait => _portrait ?? _cover;

    /// <summary>The wallpaper of the Galeria stage; the cover while the game has none.</summary>
    // While the wallpaper of a game that has one is still being read, nothing else is shown (the cover would flash and then be swapped).
    public ImageSource? WideOrCover => Wide ?? (Game.BackdropPath is null ? _portrait ?? _cover : null);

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
    public ImageSource? Wide => _wide ?? _wideLow;

    /// <summary>The wallpaper for the big background: while the wallpaper of a game that has one is still being read, nothing (never its cover for a moment).</summary>
    public ImageSource? HeroArt => Wide ?? (Game.BackdropPath is null ? _cover : null);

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
        var portraitChanged = other.PortraitPath != Game.PortraitPath;
        var wideChanged = (other.BackdropPath ?? other.CoverPath) != (Game.BackdropPath ?? Game.CoverPath);
        var hadCover = _coverWanted;
        var hadWide = _wideWanted;
        var logoChanged = other.LogoPath != Game.LogoPath;
        // A refresh that started before the game was launched must not bring the old "last played" back.
        if (Game.LastPlayed is { } mine && (other.LastPlayed is not { } theirs || theirs < mine)) other = other with { LastPlayed = mine };
        var nameChanged = other.Name != Game.Name;
        Game = other;
        if (nameChanged) // renamed (Options > Edit information): every place that shows the name follows, not only the open page
        {
            _placeholder = null;
            Raise(nameof(Name)); Raise(nameof(Initial)); Raise(nameof(PlaceholderBrush));
        }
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
        if (portraitChanged) { _portrait = null; _portraitRequested = false; Raise(nameof(Portrait)); Raise(nameof(WideOrCover)); if (hadCover) EnsureCoverLoaded(); }
        if (logoChanged) { _logo = null; _logoRequested = false; _logoFailed = false; Raise(nameof(Logo)); }
        if (wideChanged) { _wideRequested = false; _wideLow = null; _wideLowRequested = false; if (hadWide) EnsureWideLoaded(); }
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LastPlayedText)));
    }

    /// <summary>The tall cover only (the achievements tiles): the usual cover only when the game has no tall one.</summary>
    public void EnsureTallLoaded()
    {
        if (Game.PortraitPath is not { } tall) { EnsureCoverLoaded(false); return; }
        _coverWanted = true;
        if (_portraitRequested) return;
        _portraitRequested = true;
        _ = Load(tall, ImageLoader.PortraitWidth, image => { if (Game.PortraitPath != tall) return; _portrait = image; Raise(nameof(Portrait)); Raise(nameof(WideOrCover)); },
            () => { if (Game.PortraitPath == tall) _portraitRequested = false; });
    }

    /// <summary>Lets go of the big pictures (a long library scrolled through would keep every cover in memory); they load again when asked for.</summary>
    public void ReleaseImages()
    {
        if (_cover is null && _portrait is null) return;
        _cover = null; _coverRequested = false; _coverWanted = false;
        _portrait = null; _portraitRequested = false;
        Raise(nameof(Cover)); Raise(nameof(Portrait)); Raise(nameof(WideOrCover)); Raise(nameof(SkeletonVisibility));
        ImageLoader.NoteReleased();
    }

    /// <param name="withPortrait">False for the square tiles of the library grid: they only show the cover, the tall picture would be 2 MB of memory for nothing.</param>
    public void EnsureCoverLoaded(bool withPortrait = true)
    {
        _coverWanted = true;
        if (withPortrait && !_portraitRequested && Game.PortraitPath is { } tall)
        {
            _portraitRequested = true;
            _ = Load(tall, ImageLoader.PortraitWidth, image => { if (Game.PortraitPath != tall) return; _portrait = image; Raise(nameof(Portrait)); Raise(nameof(WideOrCover)); },
                () => { if (Game.PortraitPath == tall) _portraitRequested = false; });
        }
        if (_coverRequested || Game.CoverPath is null) return;
        _coverRequested = true;
        var path = Game.CoverPath;
        _ = Load(path, path.Contains("_square", StringComparison.OrdinalIgnoreCase) ? ImageLoader.SquareWidth : ImageLoader.CoverWidth, image => { if (Game.CoverPath != path) return; _cover = image; Raise(nameof(Cover)); Raise(nameof(Portrait)); Raise(nameof(WideOrCover)); Raise(nameof(SkeletonVisibility)); },
            () => { if (Game.CoverPath == path) _coverRequested = false; }); // failed (file still being written): the next request tries again
    }

    // About what the screen shows of a wide wallpaper (a little past the screen width): sharper than that is wasted memory and decode time,
    // and a 3000 px picture per game made the garbage collector pause while moving through the games.
    private static int WideDecodeWidth => ImageLoader.WallpaperWidth;

    // A small copy of the wallpaper (about 1.3 MB, saved on disk as a JPEG after the first time) is kept for the games of the Home row: it is read in a few
    // milliseconds, so the background is there the instant a game is selected or the launcher opens, before the sharp one is decoded.
    private ImageSource? _wideLow;
    private bool _wideLowRequested;
    private const int LowKeep = 24;
    private static readonly List<GameCard> LowRecent = new();

    public void EnsureWideLowLoaded(bool urgent = false)
    {
        if (_wideLow is not null || _wideLowRequested) return;
        var path = Game.BackdropPath ?? Game.CoverPath;
        if (path is null) return;
        _wideLowRequested = true;
        _ = LoadLow(path, urgent);
    }

    private async Task LoadLow(string path, bool urgent)
    {
        var image = await ImageLoader.LoadWideLowAsync(path, urgent);
        if (image is null || (Game.BackdropPath ?? Game.CoverPath) != path) { if ((Game.BackdropPath ?? Game.CoverPath) == path) _wideLowRequested = false; return; }
        _wideLow = image;
        LowRecent.Remove(this);
        LowRecent.Add(this);
        while (LowRecent.Count > LowKeep)
        {
            var old = LowRecent[0];
            LowRecent.RemoveAt(0);
            if (old == this) continue;
            old._wideLow = null; old._wideLowRequested = false;
            if (old._wide is null) { old.Raise(nameof(Wide)); old.Raise(nameof(WideOrCover)); }
        }
        if (_wide is null) { Raise(nameof(Wide)); Raise(nameof(WideOrCover)); }
    }

    // Only the wallpapers of the last few games looked at stay decoded (a 3000 px wallpaper is about 12 MB): the others are let go and read again when needed.
    private const int WideKeep = 4;
    private static readonly List<GameCard> WideRecent = new();

    private void TouchWide()
    {
        WideRecent.Remove(this);
        WideRecent.Add(this);
        while (WideRecent.Count > WideKeep)
        {
            var old = WideRecent[0];
            WideRecent.RemoveAt(0);
            if (old == this) continue;
            old._wide = null; old._wideRequested = false; old._wideWanted = false;
            old.Raise(nameof(Wide)); old.Raise(nameof(WideOrCover));
        }
    }

    public void EnsureWideLoaded()
    {
        _wideWanted = true;
        if (_wide is not null) { TouchWide(); return; }
        if (_wideRequested) return;
        var path = Game.BackdropPath ?? Game.CoverPath;
        if (path is null) return;
        _wideRequested = true;
        var big = path.Contains("_hero3840", StringComparison.OrdinalIgnoreCase);
        // First a small version, read at once (it skips the queue of the hundreds of covers), so the wallpaper is there the moment the game is in
        // front; the sharp one comes right after and replaces it.
        EnsureWideLowLoaded(urgent: true);
        _ = Load(path, big ? WideDecodeWidth : Math.Min(1600, WideDecodeWidth), image => { if ((Game.BackdropPath ?? Game.CoverPath) != path) return; _wide = image; TouchWide(); Raise(nameof(Wide)); Raise(nameof(WideOrCover)); },
            () => { if ((Game.BackdropPath ?? Game.CoverPath) == path) _wideRequested = false; });
    }

    private static async Task Load(string path, int width, Action<ImageSource> apply, Action failed, bool urgent = false)
    {
        // The file may still be half written when the art download just finished: try a few times before giving up.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var image = urgent ? await ImageLoader.LoadNowAsync(path, width) : await ImageLoader.LoadAsync(path, width);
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
    private static readonly SemaphoreSlim Gate = new(Math.Clamp(Environment.ProcessorCount / 3, 2, 4)); // few at a time: each decode briefly takes several MB of native memory

    // The pixels of a decoded picture live in native memory that the garbage collector does not see (the managed heap stays small, so it hardly ever runs):
    // after pictures are let go, a collection is asked for, or their memory would only come back at some later time.
    private static int _released;
    private static readonly System.Threading.Timer Reclaimer = new(_ =>
    {
        if (Interlocked.Exchange(ref _released, 0) == 0) return;
        GC.Collect(2, GCCollectionMode.Forced, true, false);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, true, false);
        // what is no longer used goes out of the working set (the number Task Manager shows); what is still on screen comes back by itself, from RAM, when touched
        try { EmptyWorkingSet(System.Diagnostics.Process.GetCurrentProcess().Handle); } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    });
    [System.Runtime.InteropServices.DllImport("psapi.dll")] private static extern bool EmptyWorkingSet(IntPtr process);
    public static void NoteReleased() => Interlocked.Increment(ref _released);
    /// <summary>Collects (off the interface thread) a moment after the last release.</summary>
    public static void ReclaimSoon(bool force = false) { if (force) Interlocked.Increment(ref _released); Reclaimer.Change(1500, System.Threading.Timeout.Infinite); }

    // Decoded list pictures stay in memory for the whole run, so a switch between the modes does not load them again.
    private static readonly ConcurrentDictionary<string, ImageSource> ThumbMemory = new();
    private const int ThumbWidth = 108;

    // Pictures are decoded at the size the screen can show, not at a fixed one: a 1080p screen has no use for a 3000 px wallpaper (11 MB each, against
    // 5 MB at 2016 px), and a 4K one keeps all of it. The size of the real screen is read once.
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    private static readonly int ScreenW = Math.Max(GetSystemMetrics(0), 1280);
    private static readonly int ScreenH = Math.Max(GetSystemMetrics(1), 720);
    public static int WallpaperWidth { get; } = Math.Clamp((int)Math.Round(ScreenW * 1.05), 1280, 3000);
    public static int PortraitWidth { get; } = Math.Clamp((int)Math.Round(ScreenH * 0.40), 300, 600);
    public static int CoverWidth { get; } = Math.Clamp(ScreenH / 3, 256, 480);
    public static int SquareWidth { get; } = (int)(CoverWidth * 1.45);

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

    // Small pictures (200 px) for long lists such as the achievements page: it shows ~130 games at once, and with the full cover and the tall cover decoded
    // for each of them (about 3.5 MB per game) the memory jumped by 800 MB and the garbage collector froze the screen. Here each costs ~0.2 MB.
    private static readonly ConcurrentDictionary<string, ImageSource> SmallMemory = new();
    private const int SmallWidth = 200;

    public static bool TryGetSmall(string path, out ImageSource? image)
    {
        var found = SmallMemory.TryGetValue(path, out var value);
        image = value;
        return found;
    }

    public static async Task<ImageSource?> LoadSmallAsync(string path)
    {
        await Gate.WaitAsync();
        try
        {
            var image = await Task.Run(() => DecodeSmart(path, SmallWidth));
            if (image is not null) SmallMemory[path] = image;
            return image;
        }
        finally { Gate.Release(); }
    }

    /// <summary>For the picture the person is looking at: no waiting behind the queue of the other pictures.</summary>
    public static Task<ImageSource?> LoadNowAsync(string path, int decodeWidth) => Task.Run(() => DecodeSmart(path, decodeWidth));

    private static readonly SemaphoreSlim LowGate = new(2);
    private const int LowWidth = 1024;
    public static string LowDir => Path.Combine(SettingsStore.DefaultDirectory, "cache", "wide-low2"); // (the first copies, 1024x331, had the proportion rounded off: they are not used any more)

    /// <summary>The small wallpaper: from its saved JPEG when there is one (fast), else cut from the big picture once and saved. Urgent ones skip the queue.</summary>
    public static async Task<ImageSource?> LoadWideLowAsync(string path, bool urgent)
    {
        DropOldLowCopies();
        if (!urgent) await LowGate.WaitAsync();
        try { return await Task.Run(() => ReadLow(path)); }
        finally { if (!urgent) LowGate.Release(); }
    }

    private static bool _oldLowDropped;

    private static void DropOldLowCopies()
    {
        if (_oldLowDropped) return;
        _oldLowDropped = true;
        _ = Task.Run(() =>
        {
            try { var old = Path.Combine(SettingsStore.DefaultDirectory, "cache", "wide-low"); if (Directory.Exists(old)) Directory.Delete(old, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        });
    }

    private static ImageSource? ReadLow(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return null;
            var name = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"{path.ToLowerInvariant()}|{info.LastWriteTimeUtc.Ticks}|{info.Length}|{LowWidth}"))) + ".jpg";
            var saved = Path.Combine(LowDir, name);
            if (File.Exists(saved) && Decode(saved, LowWidth) is { } fromDisk) return fromDisk;
            var image = Decode(path, LowWidth) as BitmapSource;
            if (image is null) return null;
            try
            {
                Directory.CreateDirectory(LowDir);
                var encoder = new JpegBitmapEncoder { QualityLevel = 86 };
                encoder.Frames.Add(BitmapFrame.Create(image));
                var temp = saved + ".tmp";
                using (var stream = File.Create(temp)) encoder.Save(stream);
                File.Move(temp, saved, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { }
            return image;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public static async Task<ImageSource?> LoadAsync(string path, int decodeWidth)
    {
        await Gate.WaitAsync();
        try { return await Task.Run(() => DecodeSmart(path, decodeWidth)); }
        finally { Gate.Release(); }
    }

    /// <summary>Folder of the small copies of the covers (a few tens of KB each) made at the size the tiles use.</summary>
    public static string CoverDir => Path.Combine(SettingsStore.DefaultDirectory, "cache", "covers");

    /// <summary>
    /// Covers of a store can be big files (hundreds of KB, even MB). Reading one takes a buffer of its size (it goes to the large object heap: the garbage collector then
    /// runs several times a second while a long list is scrolled) and a slow decode. The first time, the cover is decoded at tile size and saved as a small JPEG;
    /// after that the small copy is read (fast, and below the size that goes to the large heap).
    /// </summary>
    private static ImageSource? DecodeSmart(string path, int decodeWidth)
    {
        if (decodeWidth is < 150 or >= 900) return Decode(path, decodeWidth);
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return null;
            if (info.Length < 60 * 1024) return Decode(path, decodeWidth); // already small
            var name = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"{path.ToLowerInvariant()}|{info.LastWriteTimeUtc.Ticks}|{info.Length}|{decodeWidth}"))) + ".jpg";
            var saved = Path.Combine(CoverDir, name);
            if (File.Exists(saved) && Decode(saved, 0) is { } fromDisk) return fromDisk;
            var image = Decode(path, decodeWidth);
            if (image is BitmapSource source)
            {
                try
                {
                    Directory.CreateDirectory(CoverDir);
                    var encoder = new JpegBitmapEncoder { QualityLevel = 88 };
                    encoder.Frames.Add(BitmapFrame.Create(source));
                    var temp = saved + ".tmp";
                    using (var stream = File.Create(temp)) encoder.Save(stream);
                    File.Move(temp, saved, true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { /* only the small copy is missing */ }
            }
            return image;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Size for a big picture such that its proportion is the original's, to the pixel (3840x1240 gives 96x31 steps). The small and the sharp copy of a wallpaper
    /// then fill the screen exactly alike, and the background does not slide a few pixels when the sharp one replaces the small one.
    /// </summary>
    private static (int Width, int Height) ExactSize(string path, int target)
    {
        try
        {
            int ow, oh;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.None).Frames[0];
                ow = frame.PixelWidth; oh = frame.PixelHeight;
            }
            if (ow <= 0 || oh <= 0) return (target, 0);
            if (target >= ow) return (0, 0); // already smaller than asked: kept as it is (never enlarged)
            var a = ow; var b = oh;
            while (b != 0) (a, b) = (b, a % b);
            var stepW = ow / a; var stepH = oh / a;
            if (stepW <= target / 2) { var n = target / stepW; return (n * stepW, n * stepH); }
            return (target, Math.Max(1, (int)Math.Round(target * (double)oh / ow)));
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            return (target, 0);
        }
    }

    private static ImageSource? Decode(string path, int decodeWidth)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(path);
            var (width, height) = decodeWidth >= 900 ? ExactSize(path, decodeWidth) : (decodeWidth, 0);
            if (width > 0) bitmap.DecodePixelWidth = width; // decode small: keeps the memory low for big libraries
            if (height > 0) bitmap.DecodePixelHeight = height;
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
