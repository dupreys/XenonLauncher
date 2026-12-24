using XenonLauncher.Core.Steam;
using XenonLauncher.Core.Manual;
using XenonLauncher.Core;

namespace XenonLauncher.Core.Settings;

/// <summary>User preferences, persisted as JSON in %APPDATA%\LiteLauncher\settings.json.</summary>
public sealed class AppSettings
{
    // XenonLauncher interface options
    public bool ShowClock { get; set; } = true;
    /// <summary>Shows the games of the accounts that are not installed (Steam, Epic, GOG) in their library tabs.</summary>
    public bool ShowNotInstalled { get; set; } = true;
    public bool ShowHints { get; set; } = true;

    // Theme
    public string Accent { get; set; } = "#4C9AFF";
    public string Background { get; set; } = "#0F1115";
    public bool ShowBackdrop { get; set; } = true;

    /// <summary>No longer used (the banner style always shows the whole image); kept so old settings files still load.</summary>
    public bool FitBackdrop { get; set; } = true;

    /// <summary>When off, the background colour is ignored and the launcher is pure OLED black.</summary>
    public bool UseBackgroundColor { get; set; } = true;

    /// <summary>Full-screen style: the whole picture centred over a blurred copy that fills the screen. When off, the banner style (picture along the top, fading down) is used.</summary>
    public bool FullBackdrop { get; set; } = true;

    /// <summary>Fixed wallpaper instead of the game art: "" (none), "preset:id" (ready-made) or "file:path" (the user's own picture, copied into the app data folder).</summary>
    public string Wallpaper { get; set; } = "";

    /// <summary>How dark the game-art background is, 0 (none) to 0.9.</summary>
    public double BackdropDim { get; set; } = 0.35;

    /// <summary>Layout of the Home screen: "Xbox" (Clássico: row of tiles), "Panel" (Painel: featured game, grid and info tiles), "Room" (Sala: big clock and a row of icons), "Cinema" (big title, strip of games) or "Carousel" (Carrossel: big poster in the middle).</summary>
    public string HomeStyle { get; set; } = "Xbox";

    /// <summary>Highlight colour of the interface: "Blue" (default), "Green", "Purple", "Orange", "Pink" or "Red".</summary>
    public string AccentName { get; set; } = "Blue";

    /// <summary>Size of the game cards in the Library: "Small", "Medium" (default) or "Large".</summary>
    public string CardSize { get; set; } = "Medium";

    /// <summary>"Auto" (lighter effects on big screens such as 4K), "Quality" (every effect) or "Performance" (always light).</summary>
    public string PerformanceMode { get; set; } = "Auto";

    /// <summary>Shape of the game cards: "Poster" (tall cover) or "Square" (PlayStation/Xbox style, the cover fitted inside).</summary>
    public string CardShape { get; set; } = "Poster";

    /// <summary>Bigger clock in the top bar and on the "Sala" home.</summary>
    public bool BigClock { get; set; }

    /// <summary>Which Steam account the launcher uses when it opens: "Ask" (always ask, default), "Last" (the one used last time) or "Fixed" (<see cref="FixedAccountId"/>).</summary>
    public string AccountMode { get; set; } = "Ask";

    /// <summary>When the account changes in the launcher, also restart the Steam client on that account (uses the login Steam already saved).</summary>
    public bool SwitchSteamClient { get; set; } = true;

    /// <summary>SteamID64 chosen for the "Fixed" mode.</summary>
    public string? FixedAccountId { get; set; }

    /// <summary>SteamID64 used the last time.</summary>
    public string? LastAccountId { get; set; }

    /// <summary>Mode the launcher opens in: "Fullscreen" (default, made for the controller) or "Desktop" (windowed lists, like Playnite).</summary>
    public string StartMode { get; set; } = "Fullscreen";

    /// <summary>Desktop mode: closing the window (X) keeps the launcher running in the notification area; it only quits from the tray menu.</summary>
    public bool TrayOnClose { get; set; } = true;

    /// <summary>Theme of the desktop mode: "Auto" (follows Windows), "Light" or "Dark".</summary>
    public string DesktopTheme { get; set; } = "Auto";

    /// <summary>Desktop mode started with Windows: stays in the notification area instead of opening the window.</summary>
    public bool StartInTray { get; set; } = true;

    // Sound (system volume itself is not stored; Windows owns it)
    public bool UiSounds { get; set; } = true;

    /// <summary>False (default): the mouse cursor is hidden and the launcher ignores the mouse; only controller and keyboard work.</summary>
    public bool MouseEnabled { get; set; }


    /// <summary>Highlight colour of the interface: "Blue" (default), "Green", "Purple", "Pink", "Orange", "Red", "Yellow" or "White".</summary>
    public string AccentColor { get; set; } = "Blue";
    public double UiVolume { get; set; } = 0.5;

    /// <summary>Size of the full-screen interface in percent, 100 to 200 (200 is the size the screens were drawn for: good on a TV; 100 fits a small monitor).</summary>
    public int UiScale { get; set; } = 150;

    /// <summary>Select + Start held while a game is open shows the launcher's menu over it.</summary>
    public bool InGameMenu { get; set; } = true;

    /// <summary>Diagnostic mode: writes diagnostico.log with slow frames, interface stalls and garbage collector pauses.</summary>
    public bool Diagnostics { get; set; }

    /// <summary>Layout of the desktop mode's library: "Details" (list + details pane), "Hero" (big panel + grid of covers) or "Steam" (narrow list + wide details).</summary>
    public string DesktopStyle { get; set; } = "Details";

    /// <summary>What opens the menu over the game: "SelectStart" (held for a second) or "Guide" (the Xbox button, pressed).</summary>
    public string InGameMenuShortcut { get; set; } = "SelectStart";

    /// <summary>Quick Resume: a game left in the background is paused (frozen, muted) when the launcher comes to the front.</summary>
    public bool QuickResume { get; set; } = true;

    /// <summary>Memory (GB) kept free for the next game: below it the oldest paused game is closed.</summary>
    public int QuickResumeReserveGb { get; set; } = 10;

    /// <summary>Where open and paused games show on Home: "Strip" (own strip above Recentes) or "Row" (at the start of Recentes).</summary>
    public string QuickResumePlace { get; set; } = "Strip";

    /// <summary>Look of the full-screen Home: "Classic" (big title over the art), "Shelf" (Estante: tabs on top, the game in focus and a shelf of tall covers) or "Console" (tabs on top, shelf of games and cards below).</summary>
    public string HomeLook { get; set; } = "Classic";
    /// <summary>Navigation effects: the focus ring glides from cover to cover and the pages slide in from the side they come from.</summary>
    public bool NavEffects { get; set; } = true;

    /// <summary>Games ("Source:Id") that are never frozen: they are only muted while the launcher is in front.</summary>
    public List<string> NoSuspend { get; set; } = new();

    /// <summary>Open games are paused right before the PC goes to sleep, so they hold nothing while it sleeps.</summary>
    public bool SleepFreeze { get; set; } = true;

    /// <summary>Performance overlay over the game: off, minimal, row, compact or full.</summary>
    public string OverlayStyle { get; set; } = "off";
    /// <summary>The style to come back to when the counter is turned on from the in-game menu.</summary>
    public string OverlayLastStyle { get; set; } = "full";
    public string OverlayPos { get; set; } = "top-left";
    public string OverlaySize { get; set; } = "M";

    /// <summary>A pop-up over the game when an achievement of a Steam or Epic game is unlocked, and where it appears (bottom, top, bottom-right, top-right...).</summary>
    public bool AchievementPopups { get; set; } = true;

    public string AchievementPopupPos { get; set; } = "bottom";

    /// <summary>Minutes without input before the PC sleeps by itself (0 = off), on battery and plugged in.</summary>
    public int IdleSleepBattery { get; set; } = 15;
    public int IdleSleepPlugged { get; set; } = 0;
    public static readonly int[] IdleSleepChoices = { 0, 5, 10, 15, 20, 30, 45, 60, 120 };

    /// <summary>The one-time step that lets this account read frame times (Performance Log Users) was done.</summary>
    public bool FpsSetupDone { get; set; }

    // General
    public bool StartFullscreen { get; set; }

    /// <summary>Show the clock as 12-hour (AM/PM) instead of 24-hour.</summary>
    public bool Clock12Hour { get; set; }

    /// <summary>Interface language code ("en", "pt-BR", "es"); null means follow the Windows language.</summary>
    public string? Language { get; set; }

    /// <summary>Look for a newer GitHub release at startup (at most once a day).</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>Download a newer release by itself and offer to install it (the installer is checked against the size and SHA-256 GitHub lists).</summary>
    public bool AutoUpdate { get; set; } = true;

    public DateTimeOffset? LastUpdateCheck { get; set; }

    /// <summary>How the library is ordered: "Recent", "Name" or "Size".</summary>
    public string LibrarySort { get; set; } = "Recent";

    // Steam account (public info only: never a password or token)
    public string? SteamId { get; set; }
    public string? PersonaName { get; set; }
    public string? AvatarUrl { get; set; }

    // Local profile overrides (only used inside the launcher; Steam itself is never changed)
    public const int MaxNameLength = 24;

    /// <summary>Name shown instead of the Steam name. Null or empty means "use the Steam name".</summary>
    public string? CustomName { get; set; }

    /// <summary>Path of the picture the user chose (a copy kept in the app data folder).</summary>
    public string? CustomAvatarPath { get; set; }

    /// <summary>Which of the launcher's own pictures was chosen ("avatar-03"), so the profile screen can mark it. Null for a Steam or own photo.</summary>
    public string? AvatarPreset { get; set; }

    // Optional keys the user creates on the services' own sites (stored only on this PC)
    /// <summary>Steam Web API key: needed for the online friends list.</summary>
    public string? SteamWebApiKey { get; set; }

    /// <summary>SteamGridDB API key: needed to download covers, backgrounds and logos.</summary>
    public string? SteamGridDbApiKey { get; set; }

    /// <summary>Last played and minutes LiteLauncher recorded itself (Epic has no local play history), keyed by "Source:Id".</summary>
    public Dictionary<string, PlayRecord> PlayRecords { get; set; } = new();

    /// <summary>Games the user starred, as "Source:Id".</summary>
    public List<string> Favorites { get; set; } = new();

    /// <summary>Games the user hid from the lists: "Source:Id" -> the name to show in the list of hidden games.</summary>
    public Dictionary<string, string> HiddenGames { get; set; } = new();

    /// <summary>Per-game name/cover/background chosen by the user, keyed by "Source:Id".</summary>
    public Dictionary<string, GameOverride> GameOverrides { get; set; } = new();

    /// <summary>The emulator (and RetroArch core) chosen for one emulated game: game id -> "emulatorId|core". Without an entry the platform's choice is used.</summary>
    public Dictionary<string, string> GameEmulators { get; set; } = new();

    /// <summary>Launch options per game ("Source:Id" -> extra arguments), added when the game starts.</summary>
    public Dictionary<string, string> LaunchOptions { get; set; } = new();

    /// <summary>Finished play sessions (newest last), for the play time screen. Capped, see <see cref="PlayHistory.MaxSessions"/>.</summary>
    public List<PlaySession> PlaySessions { get; set; } = new();

    /// <summary>The version whose release notes were last shown ("1.2.3"), so they appear once after an update.</summary>
    public string? LastSeenVersion { get; set; }

    /// <summary>Programs the user added to the Apps tab by hand.</summary>
    public List<XenonLauncher.Core.Apps.ManualApp> ManualApps { get; set; } = new();

    /// <summary>Built-in apps (by display name) the user hid from the Apps tab.</summary>
    public List<string> HiddenApps { get; set; } = new();

    /// <summary>Pages of the menu the person hid: any of "Search", "Store", "Friends", "Achievements" (Início and Biblioteca always stay).</summary>
    public List<string> HiddenPages { get; set; } = new();

    /// <summary>Tabs of the Biblioteca the person hid: any of "Recent", "Favorites", "Steam", "Epic", "GOG", "Manual", "Apps" (Instalados always stays).</summary>
    public List<string> HiddenTabs { get; set; } = new();

    /// <summary>The order of the Apps tab: "b:Name" for built-in apps, "m:path-or-url" for added ones.</summary>
    public List<string> AppsOrder { get; set; } = new();

    /// <summary>The newest release the user was already told about, so the notice appears once.</summary>
    public string? NotifiedUpdate { get; set; }

    /// <summary>Games the user added by hand (an .exe outside Steam and Epic).</summary>
    public List<ManualGame> ManualGames { get; set; } = new();

    /// <summary>The emulators the user registered, and the ROM folder of each platform (one platform per folder).</summary>
    public List<XenonLauncher.Core.Emulation.EmulatorEntry> Emulators { get; set; } = new();
    public List<XenonLauncher.Core.Emulation.RomFolder> RomFolders { get; set; } = new();

    /// <summary>Emulated games: description, release date, developer, genres and pictures from the LaunchBox Games Database (one download of about 100 MB, once).</summary>
    public bool LaunchBoxMetadata { get; set; } = true;

    /// <summary>retroachievements.org: the user name and the Web API key (Settings > Keys on the site) to read the achievements of the emulated games.</summary>
    public string? RetroAchievementsUser { get; set; }
    public string? RetroAchievementsKey { get; set; }
    /// <summary>The login token that retroachievements.org gave for the emulators (never the password) and the user it belongs to.</summary>
    public string? RetroAchievementsToken { get; set; }
    public string? RetroAchievementsTokenUser { get; set; }

    /// <summary>ES-DE: for each system (its name) the label of the command chosen to open its games; an empty text turns the system off. Absent: the first one that can run.</summary>
    public Dictionary<string, string> EsdeChoices { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The Epic sign-in (access and refresh tokens as JSON), stored encrypted like the API keys. Never the password.</summary>
    public string? EpicTokens { get; set; }

    /// <summary>The Epic account's display name, to show who is connected.</summary>
    public string? EpicAccountName { get; set; }

    /// <summary>The games of the Epic library, read from the account on the last sync (kept so the list shows at once and offline).</summary>
    public List<XenonLauncher.Core.Epic.EpicLibraryGame> EpicLibrary { get; set; } = new();

    public DateTimeOffset? EpicSyncedAt { get; set; }

    /// <summary>Epic library items that the catalog said are not games (add-ons, tools): not asked about again.</summary>
    public List<string> EpicSkipped { get; set; } = new();

    /// <summary>The GOG sign-in (access and refresh tokens as JSON), stored encrypted. Never the password.</summary>
    public string? GogTokens { get; set; }

    public string? GogAccountName { get; set; }

    /// <summary>The games of the GOG library, read on the last sync (kept so the list shows at once and offline).</summary>
    public List<XenonLauncher.Core.Gog.GogLibraryGame> GogLibrary { get; set; } = new();

    public DateTimeOffset? GogSyncedAt { get; set; }

    /// <summary>GOG games the launcher downloaded itself (they have no GOG Galaxy registry entry).</summary>
    public List<XenonLauncher.Core.Gog.GogOwnInstall> GogInstalls { get; set; } = new();

    /// <summary>Wireless headsets the user saved in the sound panel (Windows must already have them paired).</summary>
    public List<SavedBluetoothDevice> BluetoothDevices { get; set; } = new();

    /// <summary>Connects the saved headsets by itself when they are on and in range.</summary>
    public bool BluetoothAutoConnect { get; set; } = true;

    /// <summary>Clamps values that may have been hand-edited into something unusable.</summary>
    public void Normalize()
    {
        BackdropDim = Math.Clamp(double.IsNaN(BackdropDim) ? 0.35 : BackdropDim, 0, 0.9);
        UiVolume = Math.Clamp(double.IsNaN(UiVolume) ? 0.5 : UiVolume, 0, 1);
        if (string.IsNullOrWhiteSpace(Accent)) Accent = "#4C9AFF";
        if (string.IsNullOrWhiteSpace(Background)) Background = "#0F1115";

        CustomName = string.IsNullOrWhiteSpace(CustomName) ? null : CustomName.Trim();
        if (CustomName is { Length: > MaxNameLength }) CustomName = CustomName[..MaxNameLength];
        if (string.IsNullOrWhiteSpace(CustomAvatarPath)) CustomAvatarPath = null;
        if (CustomAvatarPath is null || AvatarPreset is not { Length: <= 20 } || !System.Text.RegularExpressions.Regex.IsMatch(AvatarPreset, "^avatar-[0-9]{2}$")) AvatarPreset = null;

        PlaySessions = PlayHistory.Clean(PlaySessions);
        Wallpaper = (Wallpaper ?? "").Trim();
        if (Wallpaper.Length > 0 && !Wallpaper.StartsWith("preset:", StringComparison.Ordinal) && !Wallpaper.StartsWith("file:", StringComparison.Ordinal)) Wallpaper = "";
        if (HomeStyle is not ("Xbox" or "Panel" or "Room" or "Cinema" or "Carousel")) HomeStyle = "Xbox"; // older values ("Simple", "Cinema") never had a screen: back to the classic one
        if (AccentName is not ("Blue" or "Green" or "Purple" or "Orange" or "Pink" or "Red")) AccentName = "Blue";
        if (AccountMode is not ("Ask" or "Last" or "Fixed")) AccountMode = "Ask";
        if (!SteamLoginUsers.IsSteamId64(FixedAccountId)) FixedAccountId = null;
        if (!SteamLoginUsers.IsSteamId64(LastAccountId)) LastAccountId = null;
        if (CardSize is not ("Small" or "Medium" or "Large")) CardSize = "Medium";
        if (CardShape is not ("Poster" or "Square")) CardShape = "Poster";
        if (PerformanceMode is not ("Auto" or "Quality" or "Performance")) PerformanceMode = "Auto";
        SteamWebApiKey = string.IsNullOrWhiteSpace(SteamWebApiKey) ? null : SteamWebApiKey.Trim();
        RetroAchievementsUser = string.IsNullOrWhiteSpace(RetroAchievementsUser) ? null : RetroAchievementsUser.Trim();
        RetroAchievementsKey = string.IsNullOrWhiteSpace(RetroAchievementsKey) ? null : RetroAchievementsKey.Trim();
        if (string.IsNullOrWhiteSpace(RetroAchievementsToken)) { RetroAchievementsToken = null; RetroAchievementsTokenUser = null; }
        SteamGridDbApiKey = string.IsNullOrWhiteSpace(SteamGridDbApiKey) ? null : SteamGridDbApiKey.Trim();
        if (LibrarySort is not ("Recent" or "Name" or "Size")) LibrarySort = "Recent";
        UiScale = Math.Clamp((int)Math.Round(UiScale / 10.0) * 10, 100, 200);
        GameOverrides ??= new();
        if (OverlayStyle is not ("off" or "minimal" or "row" or "compact" or "full")) OverlayStyle = "off";
        if (OverlayLastStyle is not ("minimal" or "row" or "compact" or "full")) OverlayLastStyle = "full";
        if (OverlayPos is not ("top-left" or "top" or "top-right" or "bottom-left" or "bottom-right")) OverlayPos = "top-left";
        if (OverlaySize is not ("S" or "M" or "L")) OverlaySize = "M";
        if (AchievementPopupPos is not ("bottom" or "top" or "bottom-left" or "bottom-right" or "top-left" or "top-right")) AchievementPopupPos = "bottom";
        if (!IdleSleepChoices.Contains(IdleSleepBattery)) IdleSleepBattery = 15;
        if (!IdleSleepChoices.Contains(IdleSleepPlugged)) IdleSleepPlugged = 0;
        if (AccentColor is not ("Blue" or "Green" or "Purple" or "Pink" or "Orange" or "Red" or "Yellow" or "White")) AccentColor = "Blue";
        if (DesktopStyle is not ("Details" or "Hero" or "Steam")) DesktopStyle = "Details";
        if (InGameMenuShortcut is not ("SelectStart" or "Guide")) InGameMenuShortcut = "SelectStart";
        QuickResumeReserveGb = Math.Clamp(QuickResumeReserveGb, 2, 32);
        if (QuickResumePlace is not ("Strip" or "Row")) QuickResumePlace = "Strip";
        if (HomeLook is "Hub" or "Panel") HomeLook = "Shelf"; // the Hub and the Painel looks were replaced by the Estante in 1.0.8
        if (HomeLook is not ("Classic" or "Shelf" or "Console" or "Carousel")) HomeLook = "Classic";
        NoSuspend = (NoSuspend ?? new()).Where(k => !string.IsNullOrWhiteSpace(k)).Distinct(StringComparer.Ordinal).ToList();
        LaunchOptions = (LaunchOptions ?? new()).Where(p => !string.IsNullOrWhiteSpace(p.Key) && !string.IsNullOrWhiteSpace(p.Value)).ToDictionary(p => p.Key, p => new string(p.Value.Where(c => !char.IsControl(c)).ToArray()).Trim(), StringComparer.Ordinal);
        GameEmulators = (GameEmulators ?? new()).Where(p => !string.IsNullOrWhiteSpace(p.Key) && !string.IsNullOrWhiteSpace(p.Value)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        PlayRecords ??= new();
        HiddenGames = (HiddenGames ?? new()).Where(p => !string.IsNullOrWhiteSpace(p.Key)).ToDictionary(p => p.Key, p => p.Value ?? p.Key, StringComparer.Ordinal);
        Language = Language is "en" or "pt-BR" or "es" ? Language : null;
        BluetoothDevices = SavedBluetoothDevice.Clean(BluetoothDevices);
        EpicTokens = string.IsNullOrWhiteSpace(EpicTokens) ? null : EpicTokens;
        EpicSkipped = (EpicSkipped ?? new()).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        EpicLibrary = (EpicLibrary ?? new())
            .Where(g => g is not null && !string.IsNullOrWhiteSpace(g.AppName) && !string.IsNullOrWhiteSpace(g.Title)
                        && !string.IsNullOrWhiteSpace(g.CatalogNamespace) && !string.IsNullOrWhiteSpace(g.CatalogItemId))
            .GroupBy(g => g.AppName, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        GogTokens = string.IsNullOrWhiteSpace(GogTokens) ? null : GogTokens;
        GogLibrary = (GogLibrary ?? new())
            .Where(g => g is not null && !string.IsNullOrWhiteSpace(g.Id) && !string.IsNullOrWhiteSpace(g.Title))
            .GroupBy(g => g.Id, StringComparer.Ordinal).Select(g => g.First()).ToList();
        GogInstalls = (GogInstalls ?? new())
            .Where(g => g is not null && !string.IsNullOrWhiteSpace(g.Id) && !string.IsNullOrWhiteSpace(g.Folder) && !string.IsNullOrWhiteSpace(g.Exe))
            .GroupBy(g => g.Id, StringComparer.Ordinal).Select(g => g.First()).ToList();
        ManualGames = (ManualGames ?? new())
            .Where(g => g is not null && !string.IsNullOrWhiteSpace(g.Id) && !string.IsNullOrWhiteSpace(g.ExePath))
            .GroupBy(g => g.Id, StringComparer.Ordinal).Select(g => g.First()).ToList();
        Emulators = (Emulators ?? new())
            .Where(e => e is not null && !string.IsNullOrWhiteSpace(e.Id) && !string.IsNullOrWhiteSpace(e.ExePath))
            .GroupBy(e => e.Id, StringComparer.Ordinal).Select(g => g.First()).ToList();
        foreach (var e in Emulators) { e.Kind = string.IsNullOrWhiteSpace(e.Kind) ? "RetroArch" : e.Kind; e.Name = string.IsNullOrWhiteSpace(e.Name) ? "RetroArch" : e.Name.Trim(); }
        EsdeChoices = EsdeChoices is null ? new(StringComparer.OrdinalIgnoreCase) : new Dictionary<string, string>(EsdeChoices, StringComparer.OrdinalIgnoreCase);
        RomFolders = (RomFolders ?? new())
            .Where(f => f is not null && !string.IsNullOrWhiteSpace(f.Id) && !string.IsNullOrWhiteSpace(f.Folder) && XenonLauncher.Core.Emulation.Platforms.Find(f.Platform) is not null)
            .GroupBy(f => f.Platform, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList(); // one folder per platform
        ManualApps = (ManualApps ?? new())
            .Where(a => a is not null && (!string.IsNullOrWhiteSpace(a.Path) || !string.IsNullOrWhiteSpace(a.Url)))
            .GroupBy(a => a.Key, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        foreach (var a in ManualApps)
        {
            a.Path ??= "";
            a.Url ??= "";
            a.Name = string.IsNullOrWhiteSpace(a.Name)
                ? (a.IsWeb ? XenonLauncher.Core.Apps.AppList.SuggestWebName(a.Url) : System.IO.Path.GetFileNameWithoutExtension(a.Path))
                : a.Name.Trim();
        }
        HiddenApps = (HiddenApps ?? new()).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        AppsOrder = (AppsOrder ?? new()).Where(k => !string.IsNullOrWhiteSpace(k)).Distinct(StringComparer.Ordinal).ToList();
        Favorites = (Favorites ?? new()).Where(k => !string.IsNullOrWhiteSpace(k)).Distinct(StringComparer.Ordinal).ToList();
        foreach (var key in GameOverrides.Where(p => p.Value is null || p.Value.IsEmpty).Select(p => p.Key).ToList())
            GameOverrides.Remove(key);
    }
}
