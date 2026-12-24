using System.ComponentModel;
using System.IO;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using XenonLauncher.Core;

namespace XenonLauncher.App;

public partial class MainWindow : Window
{
    private enum SortMode { Recent, Name, Size }

    private static readonly string[] SortNames = { "Jogado pela última vez", "Alfabética", "Tamanho em disco" };
    private static readonly (string Source, string Label)[] Filters =
    {
        ("", "Todas as lojas"), ("Steam", "Steam"), ("Epic", "Epic Games Store"), ("GOG", "GOG"), ("Manual", "Adicionados por mim"), ("Emulator", "Emuladores"),
    };

    private readonly LibraryService _library = new();
    private readonly Gamepad _pad = new();
    private readonly DesktopControls _mouseMode;
    private DateTime _lastActivatedRefresh = DateTime.UtcNow;
    private DateTime _deactivatedAt = DateTime.MinValue;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _hintTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly Dictionary<string, GameCard> _cards = new();
    private List<GameCard> _all = new();

    private string _page = "Home";
    private string _tab = "Installed";
    private SortMode _sort = SortMode.Recent;
    private int _filter;
    private bool _refreshing;
    private GameCard? _hero;
    private GameCard? _focused;
    private FocusGlide _glide = null!;
    private Style? _gameTileStyle, _shelfTileStyle;

    public MainWindow()
    {
        InitializeComponent();
        _glide = new FocusGlide(GlideLayer, Root) { Smooth = Cfg.NavEffects };
        // The game page always fills the screen with the wallpaper (UniformToFill), like the Home: no Wallpaper.Attach here.
        PrepareFullscreen();
        PrepareSplash();
        HookToasts();
        // The grid scrolls itself with room around the focused tile (the default scroll puts it flush against the edge and its zoom gets cut).
        LibraryGrid.RequestBringIntoView += (_, e) => e.Handled = true;
        PadBringIntoView(StoreContent);
        PadBringIntoView(FriendsContent);
        PadBringIntoView(AchContent);
        // on the Home the X hint depends on the tile under the focus (Fechar jogo / Favoritar)
        AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) =>
        {
            GlideTo(e.NewFocus);
            if (_page == "Home") Dispatcher.BeginInvoke(new Action(ShowHints), DispatcherPriority.Background);
        }), true);
        AppsPanel.RequestBringIntoView += (_, e) => e.Handled = true;
        _clock.Tick += (_, _) => UpdateClock();
        _hintTimer.Tick += (_, _) => { _hintTimer.Stop(); ShowHints(); };
        _mouseMode = new DesktopControls(_pad);
        _mouseMode.Changed += on => { _padOnly = false; ApplyMouseMode(); MouseModeToast.Show(on, on ? AppTexts.T("Analógico esquerdo move · A clica · B botão direito · X teclado · Select + R3 desliga") : ""); };
        _pad.ButtonPressed += OnPad;
        _pad.GuideShortcut = Cfg.InGameMenuShortcut == "Guide";
        _pad.ComboHeld += OnInGameCombo;
        DiagLog.SetContext(() => $"página {_page}, visual {Cfg.HomeLook}, jogo em foco {_focused?.Name ?? "-"}, jogos abertos {_runs.Count}, menu do jogo {(_igOverlay is not null || InGameOpen ? "aberto" : "fechado")}");
        DiagLog.Apply(Cfg.Diagnostics);
    }

    /// <summary>The covers (library grid, Home rows, Estante) share one ring that glides to the tile in focus; anything else in focus hides it.</summary>
    private void GlideTo(object? focus)
    {
        _gameTileStyle ??= TryFindResource("GameTile") as Style;
        _shelfTileStyle ??= TryFindResource("ShelfTile") as Style;
        if (focus is Button button && button.Template?.FindName("Frame", button) is Border frame)
        {
            var shelf = ReferenceEquals(button.Style, _shelfTileStyle);
            if (shelf || ReferenceEquals(button.Style, _gameTileStyle))
            {
                _glide.Follow(frame, shelf ? Brushes.White : (Brush)FindResource("Ring"));
                return;
            }
        }
        _glide.Hide();
    }

    /// <summary>When a card is scrolled into view, also bring the space around it, so the zoomed focus ring is not cut by the edge.</summary>
    private static void PadBringIntoView(FrameworkElement host)
    {
        var busy = false;
        host.RequestBringIntoView += (_, e) =>
        {
            if (busy || e.TargetObject is not FrameworkElement target || target == host) return;
            e.Handled = true;
            busy = true;
            try
            {
                // a card in the first rows: go back to the very top so the heading above it shows again
                if (host.Parent is ScrollViewer scroll && target.TranslatePoint(new Point(0, 0), host).Y < 220) { scroll.ScrollToTop(); return; }
                target.BringIntoView(new Rect(-20, -20, target.ActualWidth + 40, target.ActualHeight + 40));
            }
            finally { busy = false; }
        };
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _sort = App.Settings.LibrarySort switch { "Name" => SortMode.Name, "Size" => SortMode.Size, _ => SortMode.Recent };
        PreviewMouseMove += OnRealMouseMove;
        BackgroundPad.Pin(true); // Select + R3 has to be heard over any window
        ApplyLook();
        SizeChanged += (_, _) => ApplyScale();
        ApplyScale();
        if (LibraryGrid.Parent is FrameworkElement tileHost) tileHost.SizeChanged += (_, _) => FitTiles();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        HookWindowBounds();
        ShowHints();
        _clock.Start();
        // every few minutes, while nothing heavy is open, the memory not in use goes back to Windows
        var trim = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(4) };
        trim.Tick += (_, _) => { if (!TrailerOpen && !_background) _ = Task.Run(TrimMemory); };
        trim.Start();
        // Coming back to the launcher (after a game, or after Steam/Epic) reads the library again, at most every 20 seconds.
        Deactivated += (_, _) => _deactivatedAt = DateTime.UtcNow;
        Activated += (_, _) => SetBackgroundMode(false); // the launcher is in front again: full speed at once
        Activated += (_, _) =>
        {
            // A brief loss of focus (the taskbar flashing, a notification) is not "coming back": only a real absence reads the library again.
            if ((DateTime.UtcNow - _lastActivatedRefresh).TotalSeconds < 90 || (DateTime.UtcNow - _deactivatedAt).TotalSeconds < 5 || !IsLoaded) return;
            _lastActivatedRefresh = DateTime.UtcNow;
            _ = RefreshAsync();
        };
        _pad.Start();
        if (XboxMode.Active) XboxMode.Log("XenonLauncher aberto pelo Modo Xbox.");
        ShowPage("Home");
        _ = InitPanelsAsync();
        StartDownloadWatch();
        _ = StartUpdateWatchAsync();
        Action launchBoxChanged = () => Dispatcher.BeginInvoke(new Action(RefreshEmulatorGamesSoon)); // information or pictures of the emulated games arrived
        XenonLauncher.Core.Emulation.LaunchBox.Changed += launchBoxChanged;
        Closed += (_, _) => XenonLauncher.Core.Emulation.LaunchBox.Changed -= launchBoxChanged;
        GameUpdates.Changed += OnGameUpdatesChanged;
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerMode;
        InitRunWatch();
        InitAchievementWatch();
        InitIdleSleep();
        if (XboxMode.Active) BackgroundPad.SetActive(true); // in the Xbox mode the launcher is often behind another window (Steam...): the controller mouse still needs the pad
        _ = PrefetchStoreAsync();
        StartCacheCleanup();
        InitSearch();
        await RefreshAsync();
    }

    private void OnGameUpdatesChanged() { OnGameUpdatesRefreshTiles(); if (_detail is { } card) UpdateUpdateButton(card); }

    private void OnDisplayChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(new Action(() => { RefreshWindowBounds(); ApplyScale(); }), DispatcherPriority.Background);

    private void OnClosed(object? sender, EventArgs e)
    {
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        GameUpdates.Changed -= OnGameUpdatesChanged;
        Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerMode;
        _clock.Stop();
        RestoreTaskbar();
        _pad.Dispose();
        CloseOverlay();
        SaveRuns(); // paused games stay paused for the next window
    }

    // ---- Pages ---------------------------------------------------------------------------------

    private void ShowPage(string page)
    {
        ClosePanel(false);
        CloseDetails(false);
        CloseSettings(false);
        var previousTab = _tab;
        var previousPage = _page;
        if (page == "Search") { if (_tab != "Search") _tabBeforeSearch = _tab; _tab = "Search"; page = "Library"; }
        else if (_tab == "Search") _tab = _tabBeforeSearch;
        var changed = _page != page || previousTab != _tab;
        _page = page;
        HomePage.Visibility = page == "Home" ? Visibility.Visible : Visibility.Collapsed;
        LibraryPage.Visibility = page == "Library" ? Visibility.Visible : Visibility.Collapsed;
        StorePage.Visibility = page == "Store" ? Visibility.Visible : Visibility.Collapsed;
        FriendsPage.Visibility = page == "Friends" ? Visibility.Visible : Visibility.Collapsed;
        AchPage.Visibility = page == "Achievements" ? Visibility.Visible : Visibility.Collapsed;
        NavHome.IsChecked = page == "Home";
        NavLibrary.IsChecked = page == "Library" && _tab != "Search";
        NavSearch.IsChecked = page == "Library" && _tab == "Search";
        NavStore.IsChecked = page == "Store";
        NavFriends.IsChecked = page == "Friends";
        NavAch.IsChecked = page == "Achievements";
        if (page == "Library") ApplyLibraryView();
        else if (previousPage == "Library") Dispatcher.BeginInvoke(new Action(ReleaseLibraryImages), DispatcherPriority.ApplicationIdle);
        ImageLoader.ReclaimSoon(true); // a moment after the page is shown: collect and give back what the previous page used
        if (page == "Home")
            foreach (var list in new[] { NextList.ItemsSource, RecentRow.ItemsSource })
                if (list is System.Collections.IEnumerable items) foreach (var item in items) if (item is GameCard c) c.EnsureCoverLoaded();
        if (changed)
        {
            Motion.Enter(page switch { "Home" => HomePage, "Library" => LibraryPage, "Store" => StorePage, "Achievements" => AchPage, _ => (UIElement)FriendsPage }, 16, 300, fade: false);
        }
        if (page == "Store") _ = ShowStoreAsync();
        if (page == "Friends") _ = ShowFriendsAsync();
        if (page == "Achievements") ShowAchievementsPage();
        Dispatcher.BeginInvoke(new Action(FocusContent), DispatcherPriority.Loaded);
    }

    private void OnNavClick(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string page }) ShowPage(page);
    }

    private Button? FirstRecentTile() =>
        RecentRow.ItemContainerGenerator.ContainerFromIndex(0) is DependencyObject box ? FirstButton(box) : null;

    private void FocusContent()
    {
        UIElement? target = _page == "Home" ? FirstRecentTile() : (_tab switch
        {
            "Installed" => TabInstalled,
            "Apps" => TabApps,
            "Manual" => TabManual,
            "Emulator" => TabEmu,
            "Search" => NavSearch,
            "Recent" => TabRecent,
            "Steam" => TabSteam,
            "Epic" => TabEpic,
            "GOG" => TabGog,
            _ => TabFavorites,
        });
        if (_page == "Store") target = _storeTab switch { "Deals" => StoreTabDeals, "Wish" => StoreTabWish, _ => StoreTabBrowse };
        else if (_page == "Friends") target = FirstButton(FriendsContent) ?? (UIElement)NavFriends;
        else if (_page == "Achievements") target = FirstButton(AchContent) ?? (UIElement)NavAch;
        (target ?? (_page == "Home" ? NavHome : NavLibrary)).Focus();
    }

    // ---- Library data -----------------------------------------------------------------------------

    private async Task RefreshAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        List<Game> games;
        try
        {
            games = await _library.LoadAsync();
            Reconcile(games);
            EmptyText.Text = "Nenhum jogo encontrado ainda.";
            HeroEmptyArt.Data = (Geometry)FindResource("IcoPad");
            Rebuild();
            RefocusSoon();
            TrackLibrary();
            _ = GameUpdates.CheckAsync(_library, games, OnGamesWithUpdate);
            _ = GameUpdates.CheckSteamAsync(_library.SteamPath, games, OnGamesWithUpdate);
            _ = RefreshNotInstalledAsync();
            if (!_library.AnyStoreFound && games.Count == 0)
                { EmptyText.Text = "Não encontrei Steam, Epic nem GOG neste computador."; HeroEmptyArt.Data = (Geometry)FindResource("IcoAlert"); }
        }
        finally { _refreshing = false; } // the lists are ready: what follows (web pictures) must not make an install wait
    }

    /// <summary>Keeps the same card for the same game (its pictures stay loaded), adds new games and drops the ones that are gone.</summary>
    private void Reconcile(List<Game> games)
    {
        var seen = new HashSet<string>();
        var list = new List<GameCard>(games.Count);
        foreach (var game in games)
        {
            var key = GameSorter.Key(game);
            if (!seen.Add(key)) continue;
            if (_cards.TryGetValue(key, out var card)) card.Update(game);
            else _cards[key] = card = new GameCard(game);
            list.Add(card);
        }
        foreach (var gone in _cards.Keys.Where(k => !seen.Contains(k)).ToList()) _cards.Remove(gone);
        _all = list;
        AdoptSaved();
        SyncDetail();
    }

    private IEnumerable<GameCard> ByRecent() =>
        _all.OrderByDescending(c => c.LastPlayed ?? DateTimeOffset.MinValue).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase);

    private string _homeSig = "";

    private void Rebuild()
    {
        var recent = ByRecent().ToList();

        // Home: the last game played fills the big card; the next ones go to the side list and to the row below.
        var hero = recent.FirstOrDefault();
        SetHero(hero);
        var next = recent.Skip(1).Take(3).ToList();
        foreach (var c in next) c.EnsureCoverLoaded();
        var row = recent.Take(14).ToList();
        hero?.EnsureWideLowLoaded(urgent: true);
        foreach (var c in row) c.EnsureWideLowLoaded(); // the backgrounds of the row are ready before the person gets to them
        if (InRowPlace)
        {
            var live = LiveCards();
            if (live.Count > 0) row = live.Concat(row.Where(c => !live.Contains(c))).Take(Math.Max(14, live.Count)).ToList();
        }
        // Same games as before: keep the tiles (and the controller focus) instead of building them again.
        var sig = string.Join(",", next.Select(c => c.Key)) + "|" + string.Join(",", row.Select(c => c.Key));
        if (sig != _homeSig || NextList.ItemsSource is null)
        {
            _homeSig = sig;
            string? keep = Keyboard.FocusedElement is FrameworkElement { DataContext: GameCard fc } fe && fe.IsDescendantOf(HomePage) && fe != HeroButton ? fc.Key : null;
            NextList.ItemsSource = next;
            RecentRow.ItemsSource = row;
            if (keep is not null)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    var card = row.FirstOrDefault(c => c.Key == keep);
                    if (card is not null && RecentRow.ItemContainerGenerator.ContainerFromItem(card) is DependencyObject box && FirstButton(box) is { } b) b.Focus();
                    else EnsureFocus();
                }), DispatcherPriority.Loaded);
        }

        if (_page == "Library") ApplyLibraryView();
        QueueHomePanels();
    }

    private void SetHero(GameCard? card)
    {
        var changed = !ReferenceEquals(_hero, card);
        if (_hero is not null) _hero.PropertyChanged -= OnHeroChanged;
        _hero = card;
        HeroButton.Visibility = Visibility.Collapsed; // the Home has no buttons: A on a cover opens the game, Start plays it
        HeroEmpty.Visibility = card is null ? Visibility.Visible : Visibility.Collapsed;
        if (card is null) { SyncHeroLayers(); return; }
        card.PropertyChanged += OnHeroChanged;
        card.EnsureWideLoaded();
        card.EnsureCoverLoaded();
        HeroTitle.Text = card.Name;
        card.EnsureLogoLoaded();
        UpdateHeroLogo(card);
        HeroAction.Text = card.LastPlayed is null ? "Jogar" : "Voltar a jogar";
        HeroImage.Source = card.HeroArt;
        UpdateHeroMeta(card);
        ApplyHeroLook(HeroImage.Source, changed);
        SyncHeroLayers();
    }

    /// <summary>The logo replaces the title when the game has one that loaded; otherwise the name stays as text.</summary>
    private void UpdateHeroLogo(GameCard card)
    {
        var logo = card.Logo;
        HeroLogo.Source = logo;
        HeroLogo.Visibility = logo is null ? Visibility.Collapsed : Visibility.Visible;
        HeroTitle.Visibility = logo is null && !card.LogoPending ? Visibility.Visible : Visibility.Collapsed; // no name flashing before a logo that is on its way
        System.Windows.Automation.AutomationProperties.SetName(HeroLogo, card.Name);
        SyncHeroLayers();
    }

    private void OnHeroChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not GameCard card) return;
        if (e.PropertyName is nameof(GameCard.Wide) or nameof(GameCard.Cover))
        {
            HeroImage.Source = card.HeroArt;
            ApplyHeroLook(HeroImage.Source, false);
            SyncHeroLayers();
        }
        else if (e.PropertyName == nameof(GameCard.Name)) { HeroTitle.Text = card.Name; UpdateHeroLogo(card); } // renamed: the Home follows
        else if (e.PropertyName == nameof(GameCard.Logo)) UpdateHeroLogo(card);
        else if (e.PropertyName is nameof(GameCard.LastPlayedText) or nameof(GameCard.AchText)) UpdateHeroMeta(card);
    }

    // ---- Library page -----------------------------------------------------------------------------

    private void OnTabClick(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string tab }) SelectTab(tab);
    }

    private void SelectTab(string tab)
    {
        var changed = _tab != tab;
        _tab = tab;
        ApplyLibraryView(); // no animation here: fading a whole page of tiles made every tab change heavy
    }

    private void ApplyLibraryView()
    {
        if (_tab != "Emulator") _emuFolder = null;
        if (_tab != "Search" && TabHidden(_tab)) _tab = "Installed";
        if (_page == "Library")
        {
            NavSearch.IsChecked = _tab == "Search";
            NavLibrary.IsChecked = _tab != "Search";
        }
        TabInstalled.IsChecked = _tab == "Installed";
        TabRecent.IsChecked = _tab == "Recent";
        TabFavorites.IsChecked = _tab == "Favorites";
        TabSteam.IsChecked = _tab == "Steam";
        TabEpic.IsChecked = _tab == "Epic";
        TabGog.IsChecked = _tab == "GOG";
        TabApps.IsChecked = _tab == "Apps";
        TabManual.IsChecked = _tab == "Manual";
        TabEmu.IsChecked = _tab == "Emulator";
        ApplyTabVisibility();
        if (_tab == "Emulator" && !EmuTabVisible()) _tab = "Installed";
        if (_tab == "GOG" && !GogTabVisible()) _tab = "Installed";
        var recentView = _tab == "Recent";
        var appsView = _tab == "Apps";
        var searchView = _tab == "Search";
        SearchHost.Visibility = searchView ? Visibility.Visible : Visibility.Collapsed;
        AddGameButton.Visibility = _tab == "Manual" ? Visibility.Visible : Visibility.Collapsed;
        Toolbar.Visibility = Visibility.Visible;
        FilterButton.Visibility = recentView || appsView || searchView || _tab == "Manual" || _tab == "Emulator" || IsStoreTab(_tab) ? Visibility.Collapsed : Visibility.Visible;
        SortButton.Visibility = recentView || appsView || searchView || (_tab == "Emulator" && _emuFolder is null) ? Visibility.Collapsed : Visibility.Visible;
        LibraryGrid.Visibility = recentView || appsView ? Visibility.Collapsed : Visibility.Visible;
        RecentList.Visibility = recentView ? Visibility.Visible : Visibility.Collapsed;
        AppsPanel.Visibility = appsView ? Visibility.Visible : Visibility.Collapsed;
        if (appsView)
        {
            LibraryEmpty.Visibility = Visibility.Collapsed;
            RebuildApps();
            return;
        }
        FilterText.Text = Filters[_filter].Label;
        SortText.Text = SortNames[(int)_sort];

        if (recentView)
        {
            var played = ByRecent().Where(c => c.LastPlayed is { } t && t.Year > 2000).ToList();
            BuildRecentList(played);
            CountText.Text = Count(played.Count);
            LibraryEmpty.Visibility = played.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            LibraryEmpty.Text = "Você ainda não jogou nada por aqui.";
            LibraryEmptyArt.Data = (Geometry)FindResource("IcoLibrary");
            return;
        }

        if (searchView)
        {
            var query = SearchBox.Text.Trim();
            var found = new List<GameCard>();
            if (query.Length > 0)
                found = _all.Concat(_notInstalled).GroupBy(c => c.Key).Select(g => g.First())
                    .Where(c => NameMatches(c.Name, query))
                    .OrderBy(c => c.Name.StartsWith(query, StringComparison.CurrentCultureIgnoreCase) ? 0 : 1)
                    .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            SetGrid(found);
            CountText.Text = query.Length == 0 ? "" : Count(found.Count);
            LibraryEmpty.Visibility = found.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            LibraryEmptyArt.Data = (Geometry)FindResource("IcoSearch");
            LibraryEmpty.Text = query.Length == 0 ? "Aperte Y para digitar o nome de um jogo." : $"Nenhum jogo encontrado para \"{query}\".";
            return;
        }

        if (_tab == "Emulator" && _emuFolder is null)
        {
            // the consoles: one folder for each platform that has games
            var folders = _all.Where(c => c.Game.Source == "Emulator").GroupBy(c => c.Game.Platform ?? "")
                .OrderBy(g => g.First().Game.PlatformName, StringComparer.CurrentCultureIgnoreCase)
                .Select(g => EmulatorFolderCard(g.Key, g.First().Game, g.Count())).ToList();
            SetGrid(folders);
            CountText.Text = folders.Count == 1 ? "1 plataforma" : $"{folders.Count} plataformas";
            LibraryEmpty.Visibility = folders.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            LibraryEmptyArt.Data = (Geometry)FindResource("IcoPad");
            LibraryEmpty.Text = "Nenhum jogo de emulador. Em Configurações > Emuladores, cadastre o RetroArch e a pasta de ROMs de cada plataforma.";
            return;
        }

        IEnumerable<GameCard> items = _all;
        if (_tab == "Favorites") items = items.Where(c => c.IsFavorite);
        if (_tab == "Installed") items = items.Where(c => c.Game.Source is "Steam" or "Epic" or "GOG"); // the emulated and the added games have their own tabs
        if (_tab == "Manual") items = items.Where(c => c.Game.Source == "Manual");
        if (_tab == "Emulator") items = items.Where(c => c.Game.Source == "Emulator" && c.Game.Platform == _emuFolder);
        if (IsStoreTab(_tab))
        {
            // The store's tab: the games installed from it first (in the chosen order), then the ones the account owns but are not installed.
            items = items.Where(c => c.Game.Source == _tab);
        }
        else if (Filters[_filter].Source.Length > 0) items = items.Where(c => c.Game.Source == Filters[_filter].Source);
        var shown = (_sort switch
        {
            SortMode.Name => items.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase),
            SortMode.Size => items.OrderByDescending(c => c.Game.SizeOnDisk).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => items.OrderByDescending(c => c.LastPlayed ?? DateTimeOffset.MinValue).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase),
        }).ToList();
        if (IsStoreTab(_tab)) shown.AddRange(_notInstalled.Where(c => c.Game.Source == _tab));
        SetGrid(shown);
        CountText.Text = Count(shown.Count);
        LibraryEmpty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        LibraryEmptyArt.Data = (Geometry)FindResource(IsStoreTab(_tab) ? "IcoDownload" : _tab == "Favorites" ? "IcoHeart" : "IcoPad");
        LibraryEmpty.Text = IsStoreTab(_tab) ? NotInstalledEmptyText(_tab) : _tab == "Favorites" ? "Nenhum favorito ainda. Aperte X sobre um jogo para favoritar." : _tab == "Manual" ? "Nenhum jogo adicionado. Use o botão \"Adicionar jogo\" acima para escolher o .exe de um jogo." : _tab == "Emulator" ? "Nenhum jogo de emulador. Em Configurações > Emuladores, cadastre o RetroArch e a pasta de ROMs de cada plataforma." : "Nenhum jogo aqui.";
    }

    // The grid shows the games in chunks: building hundreds of tiles at once made the tabs slow and the controller laggy.
    private const int GridChunk = 36;
    private readonly System.Collections.ObjectModel.ObservableCollection<GameCard> _gridItems = new();
    private List<GameCard> _gridAll = new();
    private string _gridSig = "";

    private void SetGrid(List<GameCard> shown)
    {
        var tabKey = _tab == "Emulator" ? "Emulator:" + _emuFolder : _tab; // the consoles and the games inside one are different lists
        var sig = tabKey + "|" + string.Join(",", shown.Select(c => c.Key));
        if (LibraryGrid.ItemsSource is null) LibraryGrid.ItemsSource = _gridItems;
        if (sig == _gridSig) return; // nothing changed: keep the tiles (and the focus) as they are
        var sameTab = _gridSig.StartsWith(tabKey + "|", StringComparison.Ordinal);
        _gridSig = sig;

        // A refresh in the background must not throw the focus away: remember the focused game and give it back.
        string? keep = null;
        if (sameTab && Keyboard.FocusedElement is FrameworkElement { DataContext: GameCard fc } fe && fe.IsDescendantOf(LibraryGrid)) keep = fc.Key;
        _gridAll = shown;
        var upTo = GridChunk;
        if (keep is not null) { var at = shown.FindIndex(c => c.Key == keep); if (at >= 0) upTo = Math.Max(upTo, at + GridChunk / 2); }
        _gridItems.Clear();
        foreach (var card in shown.Take(upTo)) _gridItems.Add(card);
        if (!sameTab) LibraryScroll.ScrollToTop();
        if (keep is not null)
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var card = _gridItems.FirstOrDefault(c => c.Key == keep) ?? _gridItems.FirstOrDefault();
                if (card is not null && LibraryGrid.ItemContainerGenerator.ContainerFromItem(card) is DependencyObject box && FirstButton(box) is { } b) b.Focus();
            }), DispatcherPriority.Loaded);
    }

    private static Button? FirstButton(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Button b) return b;
            if (FirstButton(child) is { } found) return found;
        }
        return null;
    }

    /// <summary>Adds the next chunk when the focus gets near the end of what is shown.</summary>
    private void GrowGrid(GameCard focused)
    {
        if (_gridItems.Count >= _gridAll.Count) return;
        var at = _gridItems.IndexOf(focused);
        if (at < 0 || at < _gridItems.Count - 14) return;
        foreach (var card in _gridAll.Skip(_gridItems.Count).Take(GridChunk)) _gridItems.Add(card);
    }

    private DispatcherTimer? _trimTimer;

    /// <summary>Scrolling a long library: the covers far from the screen are released and the ones coming close are loaded again, so the memory stays flat.</summary>
    private void ScheduleGridTrim()
    {
        if (_trimTimer is null)
        {
            _trimTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _trimTimer.Tick += (_, _) => { _trimTimer!.Stop(); TrimGridImages(); };
        }
        _trimTimer.Stop();
        _trimTimer.Start();
    }

    private void TrimGridImages()
    {
        if (_page != "Library" || LibraryGrid.Visibility != Visibility.Visible || LibraryScroll.ViewportHeight <= 0) return;
        var height = LibraryScroll.ViewportHeight;
        // the games that other places show (Home rows, hero, the open game page) keep their pictures
        var keep = new HashSet<GameCard>();
        foreach (var list in new[] { NextList.ItemsSource, RecentRow.ItemsSource })
            if (list is System.Collections.IEnumerable items) foreach (var item in items) if (item is GameCard c) keep.Add(c);
        if (_hero is not null) keep.Add(_hero);
        if (_detail is not null) keep.Add(_detail);
        if (_focused is not null) keep.Add(_focused);
        var near = new HashSet<GameCard>();
        foreach (var item in LibraryGrid.Items)
        {
            if (item is not GameCard card || LibraryGrid.ItemContainerGenerator.ContainerFromItem(card) is not FrameworkElement box || !box.IsLoaded) continue;
            double top;
            try { top = box.TransformToAncestor(LibraryScroll).Transform(new Point(0, 0)).Y; }
            catch (InvalidOperationException) { continue; }
            if (top > -height * 1.5 && top < height * 2.5) { near.Add(card); card.EnsureCoverLoaded(false); }
            else if (!keep.Contains(card)) card.ReleaseImages();
        }
        // the games of the other tabs (or no longer in the grid) have nothing to show here
        foreach (var card in _all) if (!near.Contains(card) && !keep.Contains(card)) card.ReleaseImages();
        ImageLoader.ReclaimSoon();
    }

    /// <summary>After leaving the Library, the covers of its games are let go (they load again, a few at a time, when it is opened).</summary>
    private void ReleaseLibraryImages()
    {
        var keep = new HashSet<GameCard>();
        foreach (var list in new[] { NextList.ItemsSource, RecentRow.ItemsSource })
            if (list is System.Collections.IEnumerable items) foreach (var item in items) if (item is GameCard c) keep.Add(c);
        if (_hero is not null) keep.Add(_hero);
        if (_detail is not null) keep.Add(_detail);
        foreach (var card in _all) if (!keep.Contains(card)) card.ReleaseImages();
        ImageLoader.ReclaimSoon();
    }

    private void OnLibraryScroll(object sender, ScrollChangedEventArgs e)
    {
        if (e.VerticalChange != 0) ScheduleGridTrim();
        if (e.VerticalChange == 0 || _gridItems.Count >= _gridAll.Count) return;
        if (LibraryScroll.VerticalOffset + LibraryScroll.ViewportHeight > LibraryScroll.ExtentHeight - 700)
            foreach (var card in _gridAll.Skip(_gridItems.Count).Take(GridChunk)) _gridItems.Add(card);
    }

    private static string Count(int n) => n == 1 ? "1 jogo" : $"{n} jogos";

    private void BuildRecentList(List<GameCard> played)
    {
        RecentList.Children.Clear();
        var week = DateTimeOffset.Now.AddDays(-7);
        void Group(string title, IEnumerable<GameCard> cards)
        {
            var list = cards.ToList();
            if (list.Count == 0) return;
            RecentList.Children.Add(new TextBlock { Text = title, FontSize = 22, Foreground = (Brush)FindResource("TextSoft"), Margin = new Thickness(0, 14, 0, 8) });
            foreach (var card in list) RecentList.Children.Add(MakeRecentRow(card));
        }
        Group("Última semana", played.Where(c => c.LastPlayed >= week));
        Group("Mais antigo", played.Where(c => c.LastPlayed < week));
    }

    private Button MakeRecentRow(GameCard card)
    {
        card.EnsureCoverLoaded();
        var cover = new Image { Stretch = Stretch.UniformToFill };
        cover.SetBinding(Image.SourceProperty, new Binding(nameof(GameCard.Cover)));
        var coverBox = new Border { Width = 112, Height = 112, CornerRadius = new CornerRadius(12), Background = (Brush)FindResource("SurfaceHi"), Child = cover };
        Round.SetRadius(cover, 12);

        var name = new TextBlock { Text = card.Name, FontSize = 26, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis };
        var date = new TextBlock { Text = card.LastPlayedText, FontSize = 22, Foreground = (Brush)FindResource("TextSoft"), Margin = new Thickness(0, 2, 0, 0) };
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24, 0, 0, 0) };
        texts.Children.Add(name);
        texts.Children.Add(date);

        var detail = card.TimeText.Length > 0 ? $"{card.SourceLabel}   ·   {card.TimeText}" : card.SourceLabel;
        var right = new TextBlock { Text = detail, FontSize = 20, Foreground = (Brush)FindResource("TextSoft"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(coverBox);
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);

        var button = new Button { Style = (Style)FindResource("GameRow"), Content = grid, DataContext = card, Margin = new Thickness(0, 2, 0, 2) };
        button.Click += OnRowClick;
        button.GotKeyboardFocus += OnItemFocus;
        return button;
    }

    private void OnFilterClick(object sender, RoutedEventArgs e)
    {
        _filter = (_filter + 1) % Filters.Length;
        ApplyLibraryView();
    }

    private void OnSortClick(object sender, RoutedEventArgs e)
    {
        _sort = (SortMode)(((int)_sort + 1) % SortNames.Length);
        SaveSort();
        ApplyLibraryView();
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        Say("Atualizando a biblioteca…");
        await RefreshAsync();
        Say("Biblioteca atualizada.");
    }

    // ---- Playing and favourites ----------------------------------------------------------------------

    private void OnCardLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: GameCard card } tile) card.EnsureCoverLoaded(!tile.IsDescendantOf(LibraryGrid));
        if (Cfg.HomeLook == "Carousel") Dispatcher.BeginInvoke(new Action(() => UpdateCarouselTilt(_focused)), DispatcherPriority.Loaded);
    }

    private void OnItemFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: GameCard card } item) { _focused = card; GrowGrid(card); if (_page == "Home" && item.IsDescendantOf(RecentRow) && !(_runs.TryGetValue(card.Key, out var fr) && fr.IsApp)) FollowHeroFocus(card); }
        if (sender is FrameworkElement fe) KeepInView(fe);
        if (Cfg.HomeLook == "Carousel" && sender is FrameworkElement { DataContext: GameCard tilted } row && row.IsDescendantOf(RecentRow)) UpdateCarouselTilt(tilted);
    }

    // Horizontal row: scroll so the focused tile (plus ring and zoom) is never cut by the window edge.
    private void KeepInView(FrameworkElement item)
    {
        if (item.IsDescendantOf(LibraryGrid) || item.IsDescendantOf(AppsPanel))
        {
            var top = item.TransformToAncestor(LibraryScroll).Transform(new Point(0, 0)).Y;
            var bottom = top + item.ActualHeight;
            const double padTop = 44, padBottom = 100; // the button hints sit over the bottom edge
            var height = LibraryScroll.ViewportHeight;
            if (top < padTop) SmoothScroll.Vertical(LibraryScroll, LibraryScroll.VerticalOffset + top - padTop);
            else if (bottom > height - padBottom) SmoothScroll.Vertical(LibraryScroll, LibraryScroll.VerticalOffset + bottom - (height - padBottom));
            return;
        }
        var scroll = item.IsDescendantOf(RecentRow) ? RecentScroll : item.IsDescendantOf(GalleryRow) ? GalleryScroll : null;
        if (scroll is null) return;
        if (Cfg.HomeLook == "Carousel" && ReferenceEquals(scroll, RecentScroll)) RecentRow.UpdateLayout(); // the cover in focus makes room around itself: measure with that
        var left = item.TransformToAncestor(scroll).Transform(new Point(0, 0)).X;
        var right = left + item.ActualWidth;
        if (Cfg.HomeLook == "Carousel" && ReferenceEquals(scroll, RecentScroll)) // Galeria: the game in focus stays in the middle
        {
            SmoothScroll.Horizontal(scroll, scroll.HorizontalOffset + left + item.ActualWidth / 2 - scroll.ViewportWidth / 2, 340);
            return;
        }
        var shelfRow = Cfg.HomeLook == "Shelf" && ReferenceEquals(scroll, RecentScroll);
        var pad = shelfRow ? 96.0 : 50.0; // Estante: the cover in focus grows, so it needs more room to each side
        var view = scroll.ViewportWidth;
        if (shelfRow && RecentRow.Items.Count > 0) // the first and the last game: all the way to the end, where the margins of the row give them room
        {
            var idx = RecentRow.Items.IndexOf(item.DataContext);
            if (idx == 0) { SmoothScroll.Horizontal(scroll, 0); return; }
            if (idx == RecentRow.Items.Count - 1) { SmoothScroll.Horizontal(scroll, scroll.ScrollableWidth); return; }
        }
        if (left < pad) SmoothScroll.Horizontal(scroll, scroll.HorizontalOffset + left - pad);
        else if (right > view - pad) SmoothScroll.Horizontal(scroll, scroll.HorizontalOffset + right - (view - pad));
    }

    private void OnHeroClick(object sender, RoutedEventArgs e)
    {
        if (_hero is not null) OpenDetails(_hero);
    }

    private void OnRowClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: GameCard card }) return;
        if (card.Game.Source == "EmulatorFolder") { OpenEmulatorFolder(card.Game.Platform ?? ""); return; }
        if (_runs.TryGetValue(card.Key, out var run) && (run.IsApp || run.Suspended)) { ActivateRun(run); return; }
        OpenDetails(card);
    }

    private void Play(GameCard card)
    {
        if (_runs.ContainsKey(card.Key)) { Say($"{card.Name} já está abrindo ou aberto."); return; }
        if (card.Game.NotInstalled) { InstallGame(card); return; }
        ShowLaunchDialog(card); // the game starts when the count ends
    }

    private void LaunchNow(GameCard card)
    {
        if (_runs.ContainsKey(card.Key)) return;
        Topmost = false; _markedFullscreen = null; // the game (or its store client) must be able to come in front of the launcher
        try
        {
            _library.Launch(card.Game, App.Settings.LaunchOptions.GetValueOrDefault(card.Key));
            var records = App.Settings.PlayRecords;
            if (!records.TryGetValue(card.Key, out var record)) records[card.Key] = record = new PlayRecord();
            record.LastPlayed = DateTimeOffset.Now;
            App.Store.Save(App.Settings);
            card.MarkPlayed();
            Rebuild();
            Say($"Abrindo {card.Name}…");
            TrackRun(card);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Say($"Não consegui abrir {card.Name}.");
        }
    }

    private void ToggleFavorite()
    {
        if (FocusedLiveRun() is { } live) { CloseLiveRun(live); return; } // on an open game X closes it (the favorite stays in the Library)
        if (_page == "Library" && _tab == "Apps" && _detail is null) return;
        if ((_detail ?? _focused) is not { } card) return;
        var favorites = App.Settings.Favorites;
        if (!favorites.Remove(card.Key)) favorites.Add(card.Key);
        App.Store.Save(App.Settings);
        card.RaiseFavorite();
        Say(card.IsFavorite ? $"{card.Name} nos favoritos." : $"{card.Name} saiu dos favoritos.");
        if (_page == "Library" && _tab == "Favorites") ApplyLibraryView();
        if (_detail == card) UpdateDetailFav();
    }

    private void Say(string text)
    {
        HintBar.Visibility = Visibility.Collapsed;
        Hint.Text = text;
        Hint.Visibility = Visibility.Visible;
        _hintTimer.Stop();
        _hintTimer.Start();
    }

    // ---- Keyboard and controller ----------------------------------------------------------------------

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (SplashActive) { EndSplash(); e.Handled = true; return; }
        if (TrailerOpen) { if (e.Key is Key.Escape or Key.Back) CloseTrailer(); else if (e.Key is Key.Space or Key.Enter) TogglePauseTrailer(); else if (e.Key is Key.Left) SeekTrailer(-10); else if (e.Key is Key.Right) SeekTrailer(10); e.Handled = true; return; }
        if (FileBrowserOpen) { if (e.Key is Key.Escape or Key.Back) FileBrowserUp(); else if (e.Key is Key.Enter or Key.Space) return; else if (e.Key is Key.Up) FileBrowserMove(-1); else if (e.Key is Key.Down) FileBrowserMove(+1); else if (e.Key is Key.PageUp) FileBrowserMove(-8); else if (e.Key is Key.PageDown) FileBrowserMove(+8); e.Handled = true; return; }
        if (NotesOpen) { if (e.Key is Key.Escape or Key.Back or Key.Enter) CloseReleaseNotes(); else if (e.Key is Key.Up) NotesScroll.ScrollToVerticalOffset(NotesScroll.VerticalOffset - 120); else if (e.Key is Key.Down) NotesScroll.ScrollToVerticalOffset(NotesScroll.VerticalOffset + 120); e.Handled = true; return; }
        if (InGameOpen) { if (e.Key is Key.Escape or Key.Back) CloseInGameMenu(resume: true); else if (e.Key is Key.Enter or Key.Space or Key.Up or Key.Down or Key.Tab) return; e.Handled = true; return; }
        if (DisplayOpen) { if (e.Key is Key.Escape or Key.Back) RevertDisplay(); else if (e.Key is Key.Enter or Key.Space or Key.Left or Key.Right or Key.Tab) return; e.Handled = true; return; }
        if (LaunchOpen) { if (e.Key is Key.Escape or Key.Back) CancelLaunch(); else if (e.Key is Key.Enter or Key.Space) return; e.Handled = true; return; }
        if (Keyboard.FocusedElement is TextBox && e.Key is Key.F or Key.P) return; // those letters are text there
        switch (e.Key)
        {
            case Key.Escape or Key.Back: GoBack(); e.Handled = true; break;
            case Key.F5: _ = RefreshAsync(); e.Handled = true; break;
            case Key.F: ToggleFavorite(); e.Handled = true; break;
            case Key.P: PlayFocused(); e.Handled = true; break;
            case Key.F9: TogglePanel("Power"); e.Handled = true; break;
            case Key.F11: ModeSwitch.To("Desktop", this); e.Handled = true; break;
            case Key.Down when SettingsEdge(FocusNavigationDirection.Down): e.Handled = true; break;
            case Key.Up when SettingsEdge(FocusNavigationDirection.Up): e.Handled = true; break;
            case Key.Down when TryMoveInSearch(FocusNavigationDirection.Down): e.Handled = true; break;
            case Key.Up when TryMoveInSearch(FocusNavigationDirection.Up): e.Handled = true; break;
            case Key.PageUp: StepTab(-1); e.Handled = true; break;
            case Key.PageDown: StepTab(+1); e.Handled = true; break;
        }
    }

    private void GoBack()
    {
        if (TrailerOpen) { CloseTrailer(); return; }
        if (FileBrowserOpen) { FileBrowserUp(); return; }
        if (NotesOpen) { CloseReleaseNotes(); return; }
        if (InGameOpen) { CloseInGameMenu(resume: true); return; }
        if (DisplayOpen) { RevertDisplay(); return; }
        if (LaunchOpen) { CancelLaunch(); return; }
        Sfx.Play("back");
        if (OskOpen) { CloseOsk(); return; }
        if (_panel == "Media" && _media is not null && _media.Back()) return;
        if (_panel is not null) { ClosePanel(); return; }
        if (GameOptions.Visibility == Visibility.Visible) { CloseGameOptions(); return; }
        if (SettingsPage.Visibility == Visibility.Visible)
        {
            if (_langOpen) { _langOpen = false; Rebuild(0); return; }
            if (_hideOpen) { _hideOpen = false; Rebuild(0); return; }
            if (AcctBack()) return;
            if (_emuView is { } ev) { _emuView = ev.StartsWith("esde:", StringComparison.Ordinal) ? "emu:" + ev[5..] : ev.StartsWith("plat:", StringComparison.Ordinal) ? "plats" : ev.StartsWith("gfx:", StringComparison.Ordinal) ? "emu:" + ev[4..] : null; Rebuild(0); return; }
            if (_modesOpen) { _modesOpen = false; Rebuild(0); return; }
            if (_storageDrive is not null) { _storageDrive = null; Rebuild(0); return; }
            CloseSettings();
            return;
        }
        if (_detail is not null) { CloseDetails(); return; }
        if (_page == "Library" && _tab == "Emulator" && _emuFolder is not null) { CloseEmulatorFolder(); return; }
        if (AchBack()) return;
        if (_page is "Library" or "Store" or "Friends" or "Achievements") ShowPage("Home");
    }

    /// <summary>LB / RB: walk through the pages of the dock (Início, Biblioteca, Pesquisar, Loja, Amigos).</summary>
    private void StepPage(int delta)
    {
        var pages = new[] { "Home", "Library", "Search", "Store", "Friends", "Achievements" }.Where(p => !PageHidden(p)).ToArray(); // the hidden ones are skipped
        var current = _page switch { "Home" => "Home", "Library" => InSearch ? "Search" : "Library", _ => _page };
        var at = Math.Max(0, Array.IndexOf(pages, current));
        ShowPage(pages[(at + delta + pages.Length) % pages.Length]);
        Sfx.Play("tab");
    }

    /// <summary>LT / RT: walk through the tabs inside the page (Biblioteca and Loja).</summary>
    private void StepTab(int delta)
    {
        XboxMode.Note($"StepTab({delta}) na página {_page}, aba {_pendingTab ?? _tab}.");
        if (_page is "Home" or "Friends" or "Achievements") return; // these pages have no tabs
        Sfx.Play("tab");
        if (_page == "Store")
        {
            var order = new[] { "Browse", "Deals", "Wish" };
            SelectStoreTab(order[(Math.Max(0, Array.IndexOf(order, _storeTab)) + delta + order.Length) % order.Length]);
            RefocusSoon();
            return;
        }
        if (_page != "Library") return;
        var tabs = new List<string> { "Installed", "Recent", "Favorites", "Steam", "Epic" };
        if (GogTabVisible()) tabs.Add("GOG");
        tabs.Add("Manual");
        if (EmuTabVisible()) tabs.Add("Emulator");
        tabs.Add("Apps");
        tabs.RemoveAll(t => t != "Installed" && TabHidden(t)); // the hidden tabs are skipped
        var from = _pendingTab ?? _tab;
        var current = tabs.IndexOf(from);
        if (current < 0) current = tabs.IndexOf(_tabBeforeSearch is "Search" ? "Installed" : _tabBeforeSearch); // coming from the search: continue from the tab it left
        _pendingTab = tabs[(Math.Max(0, current) + delta + tabs.Count) % tabs.Count];
        HighlightTab(_pendingTab); // at once and cheap; the page itself is rebuilt once the presses stop
        _tabTimer ??= new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(130) }; // Normal: a Background timer starves while the screen animates and the tab never changed
        _tabTimer.Tick -= OnTabTimer;
        _tabTimer.Tick += OnTabTimer;
        _tabTimer.Stop();
        _tabTimer.Start();
    }

    private string? _pendingTab;
    private DispatcherTimer? _tabTimer;

    private void OnTabTimer(object? sender, EventArgs e)
    {
        _tabTimer?.Stop();
        var tab = _pendingTab;
        _pendingTab = null;
        if (tab is null || _page != "Library") return;
        XboxMode.Note($"Aba da Biblioteca trocada para {tab}.");
        SelectTab(tab);
        EnsureFocus(); // at once (the tiles that had the focus are gone) and again when the page has settled
        RefocusSoon();
    }

    private void HighlightTab(string tab)
    {
        TabInstalled.IsChecked = tab == "Installed";
        TabRecent.IsChecked = tab == "Recent";
        TabFavorites.IsChecked = tab == "Favorites";
        TabSteam.IsChecked = tab == "Steam";
        TabEpic.IsChecked = tab == "Epic";
        TabGog.IsChecked = tab == "GOG";
        TabApps.IsChecked = tab == "Apps";
        TabManual.IsChecked = tab == "Manual";
        TabEmu.IsChecked = tab == "Emulator";
    }

    /// <summary>The tab change rebuilds the page and can remove the element that had the focus (the controller then stopped responding): give the focus back.</summary>
    private void RefocusSoon() => Dispatcher.BeginInvoke(new Action(EnsureFocus), DispatcherPriority.Loaded);

    private void EnsureFocus()
    {
        if (LaunchOpen || OskOpen || _panel is not null) return;
        if (FocusIsUsable()) return;
        FocusContent();
    }

    /// <summary>The focus is on something the controller can still use (not lost, not the window itself, not a tile that was just removed).</summary>
    private bool FocusIsUsable() =>
        Keyboard.FocusedElement is FrameworkElement { IsVisible: true, IsEnabled: true, IsLoaded: true, Focusable: true } fe
        && fe is not Window && PresentationSource.FromVisual(fe) is not null;

    private void OnPad(GamepadButton button)
    {
        if (button is GamepadButton.LeftTrigger or GamepadButton.RightTrigger)
            XboxMode.Note($"{button} recebido (página {_page}, janela ativa: {IsActive}, jogo na frente: {_gameInFront}, modo mouse: {_mouseMode.Active}).");
        if (_mouseMode.Active) return; // the controller is the mouse and keyboard now
        Dispatcher.BeginInvoke(new Action(EnterPadMode));
        if (IdleNoticeTakesPress()) return; // the press only cancels the "going to sleep" notice
        if (SplashActive) { Dispatcher.BeginInvoke(new Action(EndSplash)); return; }
        if (_igOverlay is { } overlay) { Dispatcher.BeginInvoke(new Action(() => overlay.HandleButton(button))); return; } // the menu over the game is open
        if (_chatKeyboard is { } chatKeyboard) { Dispatcher.BeginInvoke(new Action(() => chatKeyboard.Handle(button))); return; } // the Steam chat is in front
        if (!IsActive)
        {
            // Focus stolen for a moment (taskbar, notification) with no game running: take it back instead of going deaf.
            if (_runs.Count == 0 && WindowState != WindowState.Minimized && (DateTime.UtcNow - _deactivatedAt).TotalSeconds < 6)
            {
                // the task view, Start, Xbox app or Game Bar opened on purpose: the controller belongs to it, the launcher stays behind
                // (and also File Explorer or any other window the person opened): only the desktop, the taskbar or nothing in front give the screen back
                if (!WindowFront.ForegroundIsShellOrNone(out var sysWindow)) { XboxMode.LogOnce("fg-" + sysWindow, "Outra janela na frente (" + sysWindow + "): o launcher não toma a tela de volta."); return; }
                Dispatcher.BeginInvoke(new Action(() => { Activate(); WindowFront.BringToFront(new System.Windows.Interop.WindowInteropHelper(this).Handle); }));
            }
            return; // a game in front keeps its own controller input
        }
        if (_gameInFront && !InGameOpen) return; // the launcher is only "active" for Windows; the screen belongs to the game
        Dispatcher.BeginInvoke(new Action(() =>
        {
            try { HandlePad(button); }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NullReferenceException or IOException)
            {
                // a failed step must never leave the controller dead: put the focus back and keep going
                try { FocusContent(); } catch (InvalidOperationException) { }
            }
        }));
    }

    private void HandlePad(GamepadButton button)
    {
        {
            if (TrailerOpen) { HandleTrailerButton(button); return; }
            if (FileBrowserOpen)
            {
                if (button == GamepadButton.B) FileBrowserUp();
                else if (button == GamepadButton.A) Press();
                else if (button == GamepadButton.Up) FileBrowserMove(-1);
                else if (button == GamepadButton.Down) FileBrowserMove(+1);
                else if (button == GamepadButton.LeftShoulder) FileBrowserMove(-8);
                else if (button == GamepadButton.RightShoulder) FileBrowserMove(+8);
                return;
            }
            if (NotesOpen) { HandleNotesButton(button); return; }
            if (InGameOpen)
            {
                if (button == GamepadButton.B) CloseInGameMenu(resume: true);
                else if (button == GamepadButton.A) Press();
                else if (Keyboard.FocusedElement is UIElement igFocused)
                {
                    var dir = button switch { GamepadButton.Up => FocusNavigationDirection.Up, GamepadButton.Down => FocusNavigationDirection.Down, _ => (FocusNavigationDirection?)null };
                    if (dir is { } d) igFocused.MoveFocus(new TraversalRequest(d));
                }
                return;
            }
            if (DisplayOpen)
            {
                if (button == GamepadButton.B) RevertDisplay();
                else if (button == GamepadButton.A) Press();
                else if (Keyboard.FocusedElement is UIElement focused)
                {
                    var dir = button switch { GamepadButton.Left => FocusNavigationDirection.Left, GamepadButton.Right => FocusNavigationDirection.Right, _ => (FocusNavigationDirection?)null };
                    if (dir is { } d) focused.MoveFocus(new TraversalRequest(d));
                }
                return;
            }
            if (LaunchOpen)
            {
                if (button == GamepadButton.B) CancelLaunch();
                else if (button == GamepadButton.A) { LaunchCancel.Focus(); Press(); }
                return; // nothing else reacts while the count runs
            }
            if (OskOpen && HandleOskButton(button)) return;
            if (_panel == "Media" && _media is not null && _media.HandlePad(button)) return;
            switch (button)
            {
                case GamepadButton.Up: Move(FocusNavigationDirection.Up); break;
                case GamepadButton.Down: Move(FocusNavigationDirection.Down); break;
                case GamepadButton.Left: Move(FocusNavigationDirection.Left); break;
                case GamepadButton.Right: Move(FocusNavigationDirection.Right); break;
                case GamepadButton.A: Press(); break;
                case GamepadButton.B: GoBack(); break;
                case GamepadButton.X: ToggleFavorite(); break;
                case GamepadButton.Start: PlayFocused(); break;
                case GamepadButton.Select: TogglePanel("Power"); break;
                case GamepadButton.Y:
                    // on a game that is running (not frozen yet) Y pauses it into Quick Resume; everywhere else it searches
                    if (FocusedLiveRun() is { Suspended: false, NoFreeze: false } running) _ = PauseLiveRunAsync(running);
                    else OpenSearch(keyboard: true);
                    break;
                case GamepadButton.LeftShoulder: if (SettingsPage.Visibility != Visibility.Visible) StepPage(-1); break;
                case GamepadButton.RightShoulder: if (SettingsPage.Visibility != Visibility.Visible) StepPage(+1); break;
                case GamepadButton.LeftTrigger: if (SettingsPage.Visibility != Visibility.Visible) StepTab(-1); break;
                case GamepadButton.RightTrigger: if (SettingsPage.Visibility != Visibility.Visible) StepTab(+1); break;
            }
        }
    }

    /// <summary>In Configurações, up from the first option or down from the last one stays put (it used to jump to another section or to the close button).</summary>
    private bool SettingsEdge(FocusNavigationDirection direction)
    {
        if (SettingsPage.Visibility != Visibility.Visible || direction is not (FocusNavigationDirection.Up or FocusNavigationDirection.Down)) return false;
        if (Keyboard.FocusedElement is not Button button || !SetRows.Children.Contains(button)) return false;
        var index = SetRows.Children.IndexOf(button);
        return direction == FocusNavigationDirection.Up ? index == 0 : index == SetRows.Children.Count - 1;
    }

    /// <summary>On the search page: down from any tab goes to the search bar, and up from the bar goes back to the tab.</summary>
    private bool TryMoveInSearch(FocusNavigationDirection direction)
    {
        if (!InSearch || OskOpen || _panel is not null || _detail is not null) return false;
        var focused = Keyboard.FocusedElement;
        if (direction == FocusNavigationDirection.Down && focused is ToggleButton { Style: var st } && ReferenceEquals(st, FindResource("TabPill")))
        {
            SearchBox.Focus();
            return true;
        }
        if (direction == FocusNavigationDirection.Down && ReferenceEquals(focused, SearchBox))
        {
            if (FirstTile() is { } tile) tile.Focus();
            return true;
        }
        if (direction == FocusNavigationDirection.Up && ReferenceEquals(focused, SearchBox))
        {
            NavSearch.Focus();
            return true;
        }
        return false;
    }

    private void Move(FocusNavigationDirection direction)
    {
        if (!FocusIsUsable()) { FocusContent(); if (!FocusIsUsable()) return; }
        var before = Keyboard.FocusedElement;
        if (SettingsEdge(direction)) return; // the options of a section keep the focus inside it
        if (before is Button { Tag: "uiscale" } && direction is FocusNavigationDirection.Left or FocusNavigationDirection.Right)
        {
            var next = Cfg.UiScale + (direction == FocusNavigationDirection.Right ? 10 : -10);
            if (next is >= 100 and <= 200) { StepUiScale(next - Cfg.UiScale); Sfx.Play("move"); }
            return;
        }
        if (TryMoveInSearch(direction)) { Sfx.Play("move"); return; }
        if ((_panel == "Audio" && ReferenceEquals(before, VolumeRow) || _panel == "Power" && ReferenceEquals(before, PowerFirst)) && direction is FocusNavigationDirection.Left or FocusNavigationDirection.Right)
        {
            AdjustVolume(direction == FocusNavigationDirection.Right ? 0.05f : -0.05f);
            if (_panel == "Power") _ = FillQuickAsync();
            Sfx.Play("move");
            return;
        }
        if (before is UIElement current) current.MoveFocus(new TraversalRequest(direction));
        else FocusContent();
        if (!ReferenceEquals(before, Keyboard.FocusedElement)) Sfx.Play("move");
    }

    private void Press()
    {
        Sfx.Play("select");
        switch (Keyboard.FocusedElement)
        {
            case TextBox box: ShowOsk(box); break;
            case ToggleButton toggle: toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); break;
            case Button button: button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); break;
        }
    }
}
