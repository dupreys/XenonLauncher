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

    /// <summary>Official Steam screenshots of the game (found by name for games from other stores).</summary>
    public async Task<IReadOnlyList<ArtImage>> ShotsAsync(Game game)
    {
        try
        {
            var id = game.Source == SteamProvider.ProviderName ? game.Id : await SteamStoreSearch.FindAppIdAsync(Http, game.OriginalName ?? game.Name);
            return id is null ? Array.Empty<ArtImage>() : await SteamScreenshots.FetchAsync(Http, id);
        }
        catch (Exception) { return Array.Empty<ArtImage>(); }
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

    /// <summary>Downloads the covers of the games that are not installed (Steam's by id, Epic's and GOG's from their own addresses). True when something new was saved.</summary>
    public async Task<bool> DownloadNotInstalledCoversAsync(IReadOnlyList<Game> games)
    {
        var todo = games.Where(g => g.CoverPath is null && CoverDownloader.Urls(g, StoreArtKind.Cover).Count > 0 && !_tried.Contains(GameSorter.Key(g) + "#nicover"))
            .Take(200).ToList();
        var fetched = false;
        using var gate = new SemaphoreSlim(4);
        await Task.WhenAll(todo.Select(async game =>
        {
            if (!_tried.Add(GameSorter.Key(game) + "#nicover")) return;
            await gate.WaitAsync();
            try
            {
                if (await CoverDownloader.DownloadAsync(Http, ArtCacheDir, game, StoreArtKind.Cover) is not null) fetched = true;
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or UnauthorizedAccessException) { }
            finally { gate.Release(); }
        }));
        return fetched;
    }

    public bool AnyStoreFound => _providers.Any(p => p.Name != ManualProvider.ProviderName && p.IsAvailable);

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

    public void Launch(Game game)
    {
        var provider = _providers.FirstOrDefault(p => p.Name == game.Source);
        provider?.Launch(game);
    }

    /// <summary>Uses artwork downloaded earlier when the store's own cache has none.</summary>
    internal static Game WithCachedArt(Game game)
    {
        var cover = game.CoverPath ?? SteamGridDbArt.CachedSteamCover(ArtCacheDir, game) ?? CoverDownloader.Cached(ArtCacheDir, game, StoreArtKind.Cover) ?? SteamGridDbArt.Cached(ArtCacheDir, game, StoreArtKind.Cover);
        var hero = game.BackdropPath ?? SteamGridDbArt.CachedWideHero(ArtCacheDir, game) ?? CoverDownloader.Cached(ArtCacheDir, game, StoreArtKind.Backdrop) ?? SteamGridDbArt.Cached(ArtCacheDir, game, StoreArtKind.Backdrop);
        return cover == game.CoverPath && hero == game.BackdropPath ? game : game with { CoverPath = cover, BackdropPath = hero };
    }

    /// <summary>
    /// Fetches the covers and backgrounds still missing for Epic, GOG and added games: the game's Steam cover (found by name) and a Steam
    /// screenshot for the background. Steam games already have theirs. Returns true when something new was saved.
    /// </summary>
    public async Task<bool> DownloadMissingArtAsync(IReadOnlyList<Game> games)
    {
        await _artRun.WaitAsync();
        try
        {
            var fetched = false;
            foreach (var game in games.Where(SteamGridDbArt.Applies))
            {
                var key = GameSorter.Key(game);
                try
                {
                    // With a SteamGridDB key, its covers and backgrounds come first (they are made for this).
                    if (App.Settings.SteamGridDbApiKey is { Length: > 0 } gridKey)
                    {
                        if (game.CoverPath is null && _tried.Add(key + "#gridcover")
                            && await SteamGridDbArt.DownloadAsync(Http, gridKey, ArtCacheDir, game, StoreArtKind.Cover) is not null) fetched = true;
                        if (game.BackdropPath is null && _tried.Add(key + "#gridwide")
                            && await SteamGridDbArt.DownloadAsync(Http, gridKey, ArtCacheDir, game, StoreArtKind.Backdrop) is not null) fetched = true;
                    }
                    if (game.CoverPath is null && SteamGridDbArt.Cached(ArtCacheDir, game, StoreArtKind.Cover) is null && _tried.Add(key + "#cover"))
                    {
                        var attempt = new ArtAttempt();
                        if (await SteamGridDbArt.DownloadSteamCoverAsync(Http, ArtCacheDir, game, default, attempt) is not null) fetched = true;
                        if (attempt.NetworkFailed) _tried.Remove(key + "#cover"); // Steam was busy or unreachable: not "not found"
                    }
                    if (game.BackdropPath is null && SteamGridDbArt.Cached(ArtCacheDir, game, StoreArtKind.Backdrop) is null && _tried.Add(key + "#shot")
                        && await SteamGridDbArt.DownloadSteamShotAsync(Http, ArtCacheDir, game) is not null)
                        fetched = true;
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or UnauthorizedAccessException)
                {
                    // One game's pictures failing must not stop the others.
                }
            }
            return fetched;
        }
        finally { _artRun.Release(); }
    }
}
