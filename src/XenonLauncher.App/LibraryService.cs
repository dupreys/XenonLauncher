using System.IO;
using System.Net.Http;
using XenonLauncher.Core;
using XenonLauncher.Core.Epic;
using XenonLauncher.Core.Gog;
using XenonLauncher.Core.Manual;
using XenonLauncher.Core.Settings;
using XenonLauncher.Core.Steam;

namespace XenonLauncher.App;

/// <summary>Finds the installed games of every store and fetches the pictures that are still missing.</summary>
internal sealed class LibraryService
{
    private static readonly HttpClient Http = CreateHttp();

    /// <summary>The shared web client (also used by the settings screen to sign in to Epic and GOG).</summary>
    public static HttpClient Web => Http;

    /// <summary>For big downloads (GOG game files and installers): no 15-second limit.</summary>
    public static readonly HttpClient DownloadHttp = CreateDownloadHttp();

    private static HttpClient CreateDownloadHttp()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("XenonLauncher/0.7");
        return client;
    }

    public static string ArtCacheDir => Path.Combine(SettingsStore.DefaultDirectory, "covers");

    private readonly IReadOnlyList<IGameProvider> _providers;
    private readonly HashSet<string> _tried = new(); // downloads attempted in this run (a missing picture is asked for once)
    private readonly SemaphoreSlim _artRun = new(1, 1);

    public LibraryService()
    {
        var steamPath = SteamLocator.FindSteamPath();
        _providers = new IGameProvider[]
        {
            new SteamProvider(steamPath),
            new EpicProvider(),
            new GogProvider(() => GogProvider.ReadRegistry().Concat(App.Settings.GogInstalls.Select(g => g.ToEntry())).ToList()),
            new ManualProvider(() => App.Settings.ManualGames),
            new XenonLauncher.Core.Emulation.EmulatorProvider(() => App.Settings.Emulators, () => App.Settings.RomFolders, () => App.Settings.EsdeChoices, () => App.Settings.LaunchBoxMetadata, () => App.Settings.GameEmulators),
        };
    }

    private readonly string? _steamPath = SteamLocator.FindSteamPath();
    public string? SteamPath => _steamPath;
    private string? _steamId;

    /// <summary>Developer, description, genres, playtime and players online (Steam and GOG pages; the same game on Steam for other stores).</summary>
    public async Task<GameDetails> DetailsAsync(Game game)
    {
        try
        {
            if (_steamId is null && _steamPath is not null) _steamId = SteamLoginUsers.ReadMostRecent(_steamPath)?.SteamId64;
            return await GameInfo.FetchAsync(Http, game, _steamPath, _steamId);
        }
        catch (Exception) { return new GameDetails(); } // offline or a changed page: the screen simply shows less
    }

    /// <summary>Screenshots and trailer of the game: its Steam page (found by name for other stores), else the Xbox / Microsoft Store page, else GOG's.</summary>
    public async Task<StoreRecord?> MediaAsync(Game game)
    {
        try { return await StoreMedia.FindAsync(Http, game, Loc.Language); }
        catch (Exception) { return null; }
    }

    // ---- Games of the accounts that are not installed ------------------------------------------------

    private IReadOnlyList<OwnedGame>? _owned;
    private string? _ownedFor;
    private DateTime _ownedAt = DateTime.MinValue;

    /// <summary>Why the Steam list is empty: null, "noid" (no Steam account found on this PC) or "fetch" (no connection, or the profile's game list is private).</summary>
    public string? NotInstalledProblem { get; private set; }

    /// <summary>Why a store account could not be read: null, "signin" (the session ended) or "fetch".</summary>
    public string? EpicProblem { get; private set; }
    public string? GogProblem { get; private set; }

    public static bool EpicConnected => EpicTokens.FromJson(App.Settings.EpicTokens) is not null;
    public static bool GogConnected => GogTokens.FromJson(App.Settings.GogTokens) is not null;

    /// <summary>The program of GOG Galaxy when it is installed.</summary>
    public static string? GalaxyExe => GalaxyClient.FindExe();

    public static void SaveSettings()
    {
        try { App.Store.Save(App.Settings); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the next change saves it again */ }
    }

    /// <summary>The Steam games of the account, then the Epic and GOG ones from the libraries read in Settings; none of them installed here.</summary>
    public async Task<List<Game>> LoadNotInstalledAsync(IReadOnlyList<Game> installed)
    {
        string? steamId = null;
        try { if (_steamPath is not null) steamId = SteamLoginUsers.ReadMostRecent(_steamPath)?.SteamId64; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        var games = await LoadSteamNotInstalledAsync(installed, steamId);
        games.AddRange(await Task.Run(() => EpicNotInstalled(installed)));
        games.AddRange(await Task.Run(() => GogNotInstalled(installed)));
        return games.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private async Task<List<Game>> LoadSteamNotInstalledAsync(IReadOnlyList<Game> installed, string? steamId)
    {
        NotInstalledProblem = null;
        if (string.IsNullOrWhiteSpace(steamId)) { NotInstalledProblem = "noid"; return new List<Game>(); }
        if (_owned is null || _ownedFor != steamId || DateTime.UtcNow - _ownedAt > TimeSpan.FromMinutes(15))
        {
            var fetched = await SteamOwnedGames.FetchAsync(Http, steamId, App.Settings.SteamWebApiKey);
            if (fetched is null) { NotInstalledProblem = "fetch"; return new List<Game>(); }
            _owned = fetched;
            _ownedFor = steamId;
            _ownedAt = DateTime.UtcNow;
        }
        var ids = installed.Where(g => g.Source == SteamProvider.ProviderName).Select(g => g.Id).ToHashSet();
        var games = SteamOwnedGames.NotInstalled(_owned, ids, _steamPath).ToList();
        games.RemoveAll(g => App.Settings.HiddenGames.ContainsKey(GameSorter.Key(g)));
        await Task.Run(() => { for (var i = 0; i < games.Count; i++) games[i] = WithCachedArt(GameOverrides.Apply(games[i], App.Settings.GameOverrides)); });
        return games;
    }

    private List<Game> EpicNotInstalled(IReadOnlyList<Game> installed)
    {
        var apps = installed.Where(g => g.Source == EpicProvider.ProviderName).Select(g => g.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var items = installed.Where(g => g.Source == EpicProvider.ProviderName && g.CatalogItemId is not null).Select(g => g.CatalogItemId!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var games = new List<Game>();
        foreach (var owned in App.Settings.EpicLibrary)
        {
            if (apps.Contains(owned.AppName) || items.Contains(owned.CatalogItemId)) continue;
            var game = new Game(EpicProvider.ProviderName, owned.AppName, owned.Title)
            {
                NotInstalled = true,
                CatalogNamespace = owned.CatalogNamespace,
                CatalogItemId = owned.CatalogItemId,
                CoverUrl = owned.CoverUrl,
                WideUrl = owned.WideUrl,
                LogoUrl = owned.LogoUrl,
            };
            if (App.Settings.HiddenGames.ContainsKey(GameSorter.Key(game))) continue;
            games.Add(WithCachedArt(GameOverrides.Apply(game, App.Settings.GameOverrides)));
        }
        return games;
    }

    private List<Game> GogNotInstalled(IReadOnlyList<Game> installed)
    {
        var ids = installed.Where(g => g.Source == GogProvider.ProviderName).Select(g => g.Id).ToHashSet(StringComparer.Ordinal);
        var games = new List<Game>();
        foreach (var owned in App.Settings.GogLibrary)
        {
            if (ids.Contains(owned.Id)) continue;
            var game = new Game(GogProvider.ProviderName, owned.Id, owned.Title) { NotInstalled = true, Slug = owned.Slug, CoverUrl = owned.ImageBase };
            if (App.Settings.HiddenGames.ContainsKey(GameSorter.Key(game))) continue;
            games.Add(WithCachedArt(GameOverrides.Apply(game, App.Settings.GameOverrides)));
        }
        return games;
    }

    /// <summary>Reads the Epic and GOG libraries when the last read is older than six hours. True when something was read.</summary>
    public async Task<bool> SyncAccountsAsync()
    {
        var any = false;
        var s = App.Settings;
        if (EpicTokens.FromJson(s.EpicTokens) is { } et && !(s.EpicSyncedAt is { } el && DateTimeOffset.Now - el < TimeSpan.FromHours(6) && s.EpicLibrary.Count > 0))
        {
            try
            {
                var client = new EpicAccountClient(Http);
                var fresh = await client.EnsureFreshAsync(et);
                if (!ReferenceEquals(fresh, et)) { s.EpicTokens = fresh.ToJson(); SaveSettings(); }
                var skipped = new HashSet<string>(s.EpicSkipped, StringComparer.OrdinalIgnoreCase);
                s.EpicLibrary = await client.ReadLibraryAsync(fresh, s.EpicLibrary, skipped);
                s.EpicSkipped = skipped.ToList();
                s.EpicSyncedAt = DateTimeOffset.Now;
                EpicProblem = null;
                SaveSettings();
                any = true;
            }
            catch (EpicSignInException) { s.EpicTokens = null; EpicProblem = "signin"; SaveSettings(); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException) { EpicProblem = "fetch"; }
        }
        if (GogTokens.FromJson(s.GogTokens) is { } gt && !(s.GogSyncedAt is { } gl && DateTimeOffset.Now - gl < TimeSpan.FromHours(6) && s.GogLibrary.Count > 0))
        {
            try
            {
                var client = new GogAccountClient(Http);
                var fresh = await client.EnsureFreshAsync(gt);
                if (!ReferenceEquals(fresh, gt)) { s.GogTokens = fresh.ToJson(); SaveSettings(); }
                s.GogLibrary = await client.ReadLibraryAsync(fresh);
                s.GogSyncedAt = DateTimeOffset.Now;
                GogProblem = null;
                SaveSettings();
                any = true;
            }
            catch (GogSignInException) { s.GogTokens = null; GogProblem = "signin"; SaveSettings(); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { GogProblem = "fetch"; }
        }
        return any;
    }

    /// <summary>The Epic session ready to use (refreshed when needed); null when not connected or the session ended.</summary>
    public async Task<EpicTokens?> FreshEpicTokensAsync()
    {
        var tokens = EpicTokens.FromJson(App.Settings.EpicTokens);
        if (tokens is null) return null;
        try
        {
            var fresh = await new EpicAccountClient(Http).EnsureFreshAsync(tokens);
            if (!ReferenceEquals(fresh, tokens)) { App.Settings.EpicTokens = fresh.ToJson(); SaveSettings(); }
            return fresh;
        }
        catch (EpicSignInException) { App.Settings.EpicTokens = null; EpicProblem = "signin"; SaveSettings(); return null; }
    }

    /// <summary>The GOG session ready to use (refreshed when needed); null when not connected or the session ended.</summary>
    public async Task<GogTokens?> FreshGogTokensAsync()
    {
        var tokens = GogTokens.FromJson(App.Settings.GogTokens);
        if (tokens is null) return null;
        try
        {
            var fresh = await new GogAccountClient(Http).EnsureFreshAsync(tokens);
            if (!ReferenceEquals(fresh, tokens)) { App.Settings.GogTokens = fresh.ToJson(); SaveSettings(); }
            return fresh;
        }
        catch (GogSignInException) { App.Settings.GogTokens = null; GogProblem = "signin"; SaveSettings(); return null; }
    }

    public bool AnyStoreFound => _providers.Any(p => p.Name is not (ManualProvider.ProviderName or XenonLauncher.Core.Emulation.EmulatorProvider.ProviderName) && p.IsAvailable);

    private static HttpClient CreateHttp()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 64 * 1024 * 1024 };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("XenonLauncher/0.1");
        return client;
    }

    public async Task<List<Game>> LoadAsync()
    {
        var games = new List<Game>();
        foreach (var provider in _providers.Where(p => p.IsAvailable))
        {
            try { games.AddRange(await provider.GetGamesAsync()); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The store may be rewriting its files right now: the next refresh picks them up.
            }
        }

        games.RemoveAll(g => App.Settings.HiddenGames.ContainsKey(GameSorter.Key(g)));
        // Looking up each game's pictures on disk is many small file checks: keep them off the interface thread.
        return await Task.Run(() =>
        {
            for (var i = 0; i < games.Count; i++)
                games[i] = WithCachedArt(PlayTracker.Apply(GameOverrides.Apply(games[i], App.Settings.GameOverrides), App.Settings.PlayRecords));
            return games;
        });
    }

    public void Launch(Game game, string? extraArgs = null)
    {
        var provider = _providers.FirstOrDefault(p => p.Name == game.Source);
        provider?.Launch(game, extraArgs);
    }

    /// <summary>Uses artwork downloaded earlier when the store's own cache has none.</summary>
    internal static Game WithCachedArt(Game game)
    {
        string? cover, hero;
        if (game.Source == "GOG")
        {
            // GOG's own pictures are small and cropped: Steam's cover and SteamGridDB's art (made for these tiles) come first; GOG's are the fallback.
            cover = SteamGridDbArt.CachedSteamCover(ArtCacheDir, game) ?? SteamGridDbArt.Cached(ArtCacheDir, game, StoreArtKind.Cover) ?? game.CoverPath ?? CoverDownloader.Cached(ArtCacheDir, game, StoreArtKind.Cover);
            hero = SteamGridDbArt.CachedWideHero(ArtCacheDir, game) ?? SteamGridDbArt.Cached(ArtCacheDir, game, StoreArtKind.Backdrop) ?? game.BackdropPath;
        }
        else
        {
            cover = game.CoverPath ?? SteamGridDbArt.CachedSteamCover(ArtCacheDir, game) ?? CoverDownloader.Cached(ArtCacheDir, game, StoreArtKind.Cover) ?? SteamGridDbArt.Cached(ArtCacheDir, game, StoreArtKind.Cover);
            hero = game.BackdropPath ?? SteamGridDbArt.CachedWideHero(ArtCacheDir, game) ?? CoverDownloader.Cached(ArtCacheDir, game, StoreArtKind.Backdrop) ?? SteamGridDbArt.Cached(ArtCacheDir, game, StoreArtKind.Backdrop);
        }
        // SteamGridDB's 3840x1240 hero (the sharpest wallpaper there is) comes before every other wallpaper, for every store.
        if (SteamGridDbArt.CachedHero3840(ArtCacheDir, game) is { } wide) hero = wide;
        // The tall cover (600x900) for the Galeria look is kept apart: the square one below replaces the cover of every other look.
        // Steam's own cover already is 600x900; Epic's and GOG's have other proportions (3:4...), so for them only SteamGridDB's and Steam's 600x900 count.
        // SteamGridDB's best 600x900 comes first, for every store (Steam too).
        var portrait = SteamGridDbArt.CachedPortrait(ArtCacheDir, game) ?? (game.Source == "Steam"
            ? (cover is { } own0 && !own0.Contains("_square", StringComparison.OrdinalIgnoreCase) ? cover : CoverDownloader.Cached(ArtCacheDir, game, StoreArtKind.Cover))
            : SteamGridDbArt.Cached(ArtCacheDir, game, StoreArtKind.Cover) ?? SteamGridDbArt.CachedSteamCover(ArtCacheDir, game));
        // SteamGridDB's square cover (1024x1024 / 512x512) fits the square tiles exactly: it comes before the other covers.
        if (SteamGridDbArt.CachedSquare(ArtCacheDir, game) is { } square) cover = square;
        // A picture the user chose for this game always wins.
        if (App.Settings.GameOverrides.TryGetValue(GameSorter.Key(game), out var own))
        {
            if (own.CoverPath is { } oc && File.Exists(oc)) { cover = game.CoverPath; portrait = SteamGridDbArt.CachedPortrait(ArtCacheDir, game); } // the Galeria keeps its 600x900 (SteamGridDB) even then: a chosen cover is usually not 2:3
            if (own.BackdropPath is { } ob && File.Exists(ob)) hero = game.BackdropPath;
        }
        // The logo (SteamGridDB) that replaces the title on the Home; one the user chose wins.
        var logo = game.LogoPath ?? SteamGridDbArt.CachedLogo(ArtCacheDir, game);
        return cover == game.CoverPath && hero == game.BackdropPath && logo == game.LogoPath && portrait == game.PortraitPath ? game : game with { CoverPath = cover, BackdropPath = hero, LogoPath = logo, PortraitPath = portrait };
    }

    // ---- Pictures (covers and wallpapers) ----------------------------------------------------------------------------

    /// <summary>What the art download is doing now, for the bell panel.</summary>
    public sealed class ArtProgress
    {
        private readonly object _lock = new();
        private readonly Dictionary<string, (int Done, int Total)> _stores = new();
        public bool Active { get; private set; }
        public int Total { get; private set; }
        public int Done { get; private set; }
        public string? Current { get; private set; }

        public void Start(IEnumerable<string> stores)
        {
            lock (_lock)
            {
                _stores.Clear();
                foreach (var g in stores.GroupBy(s => s)) _stores[g.Key] = (0, g.Count());
                Total = _stores.Values.Sum(v => v.Total);
                Done = 0;
                Active = Total > 0;
            }
        }

        public void Enter(string store) { lock (_lock) Current = store; }

        public void Step(string store)
        {
            lock (_lock)
            {
                Done++;
                if (_stores.TryGetValue(store, out var v)) _stores[store] = (v.Done + 1, v.Total);
            }
        }

        public void Finish() { lock (_lock) { Active = false; Current = null; } }

        /// <summary>"Steam 120/120 · Epic 30/60 · GOG 0/30", in the order the stores are done.</summary>
        public string Breakdown()
        {
            lock (_lock)
                return string.Join("  ·  ", ArtOrder.Where(_stores.ContainsKey).Select(s => $"{StoreName(s)} {_stores[s].Done}/{_stores[s].Total}"));
        }

        private static string StoreName(string s) => s == "Manual" ? "Adicionados" : s == "Emulator" ? "Emuladores" : s;
    }

    /// <summary>Stores in the order their pictures are downloaded.</summary>
    private static readonly string[] ArtOrder = { "Steam", "Epic", "GOG", "Manual", "Emulator" };

    public ArtProgress Art { get; } = new();
    private readonly HashSet<string> _artDone = new();
    private readonly object _triedLock = new();

    // Pictures that were looked for and not found are not asked for again at every start (the log showed the same games every time), only after a week.
    private static readonly string MissFile = Path.Combine(XenonLauncher.Core.Settings.SettingsStore.DefaultDirectory, "cache", "art-miss.json");
    private static Dictionary<string, DateTime>? _miss;
    private static readonly object MissLock = new();

    private static bool RecentMiss(string key)
    {
        lock (MissLock)
        {
            if (_miss is null)
            {
                try { _miss = File.Exists(MissFile) ? System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, DateTime>>(File.ReadAllText(MissFile)) : null; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
                _miss ??= new();
            }
            return _miss.TryGetValue(key, out var at) && DateTime.UtcNow - at < TimeSpan.FromDays(7);
        }
    }

    private static void NoteMiss(string key)
    {
        lock (MissLock)
        {
            if (!RecentMissUnlocked(key)) _miss![key] = DateTime.UtcNow;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(MissFile)!);
                File.WriteAllText(MissFile, System.Text.Json.JsonSerializer.Serialize(_miss));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static bool RecentMissUnlocked(string key) => _miss is not null && _miss.TryGetValue(key, out var at) && DateTime.UtcNow - at < TimeSpan.FromDays(7);

    private bool TryOnce(string key)
    {
        lock (_triedLock) return _tried.Add(key);
    }

    private static bool NeedsWide(Game game) =>
        App.Settings.SteamGridDbApiKey is { Length: > 0 } && (SteamGridDbArt.NeedsHero3840(ArtCacheDir, game) || SteamGridDbArt.NeedsSquare(ArtCacheDir, game) || (game.LogoPath is null && SteamGridDbArt.NeedsLogo(ArtCacheDir, game)));

    /// <summary>The Galeria look wants the tall cover (600x900) of every game, besides the square one.</summary>
    private static bool NeedsPortrait(Game game) => App.Settings.HomeLook is "Carousel" or "Shelf" &&
        ((App.Settings.SteamGridDbApiKey is { Length: > 0 } && SteamGridDbArt.NeedsPortrait(ArtCacheDir, game)) || (game.PortraitPath is null && SteamGridDbArt.Applies(game)));

    private bool NeedsArt(Game game)
    {
        if (NeedsWide(game)) return true;
        if (NeedsPortrait(game)) return true;
        if (game.Source == "Steam") return game.CoverPath is null && CoverDownloader.Urls(game, StoreArtKind.Cover).Count > 0;
        if (!SteamGridDbArt.Applies(game)) return false;
        return NoCover(game) || NoHero(game);
    }

    private static bool NoCover(Game game) => game.Source == "GOG"
        ? SteamGridDbArt.CachedSteamCover(ArtCacheDir, game) is null && SteamGridDbArt.Cached(ArtCacheDir, game, StoreArtKind.Cover) is null
        : game.CoverPath is null;

    private static bool NoHero(Game game) => game.Source == "GOG"
        ? SteamGridDbArt.CachedWideHero(ArtCacheDir, game) is null && SteamGridDbArt.Cached(ArtCacheDir, game, StoreArtKind.Backdrop) is null
        : game.BackdropPath is null;

    /// <summary>
    /// Downloads the covers and wallpapers still missing, one store after the other: Steam first, then Epic, then GOG (then added games).
    /// Installed and not installed games are done together. Returns true when something new was saved.
    /// </summary>
    public async Task<bool> DownloadArtAsync(IReadOnlyList<Game> installed, IReadOnlyList<Game> notInstalled)
    {
        await _artRun.WaitAsync();
        try
        {
            // Checking every game's pictures on disk (hundreds of games) is slow: never on the interface thread.
            var all = installed.Concat(notInstalled).ToList();
            var work = await Task.Run(() => all
                .GroupBy(GameSorter.Key).Select(g => g.First())
                .Where(g => NeedsArt(g) && (!_artDone.Contains(GameSorter.Key(g)) || NeedsPortrait(g))) // the Galeria asks again for the tall covers that are still missing
                .ToList());
            if (work.Count == 0) return false;

            Art.Start(work.Select(g => g.Source));
            var fetched = false;
            try
            {
                foreach (var store in ArtOrder)
                {
                    var games = work.Where(g => g.Source == store).ToList();
                    if (games.Count == 0) continue;
                    Art.Enter(store);
                    using var gate = new SemaphoreSlim(store == "Steam" ? 6 : 3);
                    await Task.WhenAll(games.Select(async game =>
                    {
                        await gate.WaitAsync();
                        try
                        {
                            if (await ArtForGameAsync(game)) fetched = true;
                        }
                        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or UnauthorizedAccessException)
                        {
                            // One game's pictures failing must not stop the others.
                        }
                        finally
                        {
                            lock (_triedLock) _artDone.Add(GameSorter.Key(game));
                            Art.Step(store);
                            gate.Release();
                        }
                    }));
                }
            }
            finally { Art.Finish(); }
            if (fetched) ArtSlimmer.RunSoon(ArtCacheDir, 20000);
            return fetched;
        }
        finally { _artRun.Release(); }
    }

    private async Task<bool> ArtForGameAsync(Game game)
    {
        var fetched = false;
        var key = GameSorter.Key(game);

        // The store's own pictures: Steam's by id, Epic's from the addresses the library gave (GOG's own is the last resort, below).
        if ((game.NotInstalled || game.Source == "Steam") && game.Source != "GOG")
        {
            if (game.CoverPath is null && CoverDownloader.Urls(game, StoreArtKind.Cover).Count > 0 && TryOnce(key + "#nicover")
                && await CoverDownloader.DownloadAsync(Http, ArtCacheDir, game, StoreArtKind.Cover) is not null) fetched = true;
            if (game.Source == "Epic" && game.BackdropPath is null && CoverDownloader.Urls(game, StoreArtKind.Backdrop).Count > 0 && TryOnce(key + "#niwide")
                && await CoverDownloader.DownloadAsync(Http, ArtCacheDir, game, StoreArtKind.Backdrop) is not null) fetched = true;
        }
        // The 3840x1240 wallpaper from SteamGridDB (needs the user's key), for every game.
        if (App.Settings.SteamGridDbApiKey is { Length: > 0 } wideKey && SteamGridDbArt.NeedsHero3840(ArtCacheDir, game) && TryOnce(key + "#grid3840"))
        {
            var before = SteamGridDbArt.CachedHero3840(ArtCacheDir, game);
            if (await SteamGridDbArt.DownloadHero3840Async(Http, wideKey, ArtCacheDir, game) is { } saved && saved != before) fetched = true;
            else lock (_triedLock) { if (SteamGridDbArt.NeedsHero3840(ArtCacheDir, game)) _tried.Remove(key + "#grid3840"); } // a network failure: next time
        }
        // The square cover (needs the key too).
        if (App.Settings.SteamGridDbApiKey is { Length: > 0 } sqKey && SteamGridDbArt.NeedsSquare(ArtCacheDir, game) && TryOnce(key + "#gridsq"))
        {
            if (await SteamGridDbArt.DownloadSquareAsync(Http, sqKey, ArtCacheDir, game) is not null) fetched = true;
            else lock (_triedLock) { if (SteamGridDbArt.NeedsSquare(ArtCacheDir, game)) _tried.Remove(key + "#gridsq"); }
        }
        // The logo for the Home title (needs the key too).
        if (App.Settings.SteamGridDbApiKey is { Length: > 0 } logoKey && game.LogoPath is null && SteamGridDbArt.NeedsLogo(ArtCacheDir, game) && TryOnce(key + "#gridlogo"))
        {
            if (await SteamGridDbArt.DownloadLogoAsync(Http, logoKey, ArtCacheDir, game) is not null) fetched = true;
            else lock (_triedLock) { if (SteamGridDbArt.NeedsLogo(ArtCacheDir, game)) _tried.Remove(key + "#gridlogo"); }
        }
        // Galeria: the 600x900 cover (SteamGridDB first, then Steam's own).
        if (NeedsPortrait(game) && !RecentMiss(key + "#portrait" + (App.Settings.SteamGridDbApiKey is { Length: > 0 } ? "k" : "")) && TryOnce(key + "#portrait"))
        {
            var hasKey = App.Settings.SteamGridDbApiKey is { Length: > 0 };
            string? got = null;
            var networkFailed = false;
            if (hasKey) got = await SteamGridDbArt.DownloadPortraitAsync(Http, App.Settings.SteamGridDbApiKey!, ArtCacheDir, game);
            var via = "SteamGridDB";
            if (got is null && SteamGridDbArt.Applies(game))
            {
                var attempt = new ArtAttempt();
                got = await SteamGridDbArt.DownloadSteamCoverAsync(Http, ArtCacheDir, game, default, attempt);
                via = "Steam";
                networkFailed = attempt.NetworkFailed;
                if (attempt.NetworkFailed) lock (_triedLock) _tried.Remove(key + "#portrait");
            }
            if (got is not null) fetched = true;
            else if (!networkFailed) NoteMiss(key + "#portrait" + (hasKey ? "k" : "")); // not found: not asked again at every start, only after a week
            XboxMode.Note($"Galeria, capa 600x900 de \"{game.Name}\" ({game.Source}): " + (got is null ? $"não achei (chave do SteamGridDB: {(hasKey ? "sim" : "não")})." : $"baixada de {via}."));
        }
        if (!SteamGridDbArt.Applies(game)) return fetched;

        // For GOG the cover the store gave does not count: SteamGridDB / Steam art is wanted anyway.
        var noCover = NoCover(game);
        var noHero = NoHero(game);

        // With a SteamGridDB key, its covers and backgrounds come first (they are made for this).
        if (App.Settings.SteamGridDbApiKey is { Length: > 0 } gridKey)
        {
            if (noCover && TryOnce(key + "#gridcover")
                && await SteamGridDbArt.DownloadAsync(Http, gridKey, ArtCacheDir, game, StoreArtKind.Cover) is not null) fetched = true;
            if (noHero && TryOnce(key + "#gridwide")
                && await SteamGridDbArt.DownloadAsync(Http, gridKey, ArtCacheDir, game, StoreArtKind.Backdrop) is not null) fetched = true;
        }
        if (noCover && SteamGridDbArt.Cached(ArtCacheDir, game, StoreArtKind.Cover) is null && TryOnce(key + "#cover"))
        {
            var attempt = new ArtAttempt();
            if (await SteamGridDbArt.DownloadSteamCoverAsync(Http, ArtCacheDir, game, default, attempt) is not null) fetched = true;
            if (attempt.NetworkFailed) lock (_triedLock) _tried.Remove(key + "#cover"); // Steam was busy or unreachable: not "not found"
        }
        if (noHero && SteamGridDbArt.Cached(ArtCacheDir, game, StoreArtKind.Backdrop) is null && TryOnce(key + "#shot")
            && await SteamGridDbArt.DownloadSteamShotAsync(Http, ArtCacheDir, game) is not null)
            fetched = true;

        // GOG: its own (cropped) picture only when SteamGridDB and Steam had nothing.
        if (game.Source == "GOG" && game.CoverPath is null && NoCover(game) && CoverDownloader.Urls(game, StoreArtKind.Cover).Count > 0 && TryOnce(key + "#nicover")
            && await CoverDownloader.DownloadAsync(Http, ArtCacheDir, game, StoreArtKind.Cover) is not null) fetched = true;
        return fetched;
    }
}
