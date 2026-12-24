using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using XenonLauncher.Core;
using XenonLauncher.Core.Manual;

namespace XenonLauncher.App;

/// <summary>
/// Desktop mode: the same library as the full-screen mode, as lists in a window that looks like File Explorer on Windows 11
/// (navigation pane on the left, list in the middle, details pane on the right).
/// </summary>
public partial class DesktopWindow : Window
{
    private enum SortBy { Name, Store, Time, Last }

    private sealed class Run
    {
        public required GameCard Card;
        public required string Folder;
        public DateTime Started = DateTime.UtcNow;
        public bool Running;
        public int Misses;
        public bool Stopping;
    }

    private readonly LibraryService _library = new();
    private readonly Dictionary<string, GameCard> _installed = new();
    private readonly Dictionary<string, GameCard> _missing = new();
    private readonly Dictionary<string, Run> _runs = new();
    internal bool HasRunningGames => _runs.Count > 0;
    private readonly DispatcherTimer _runTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool _light;
    private bool _mica;
    private bool _refreshing;
    private bool _runBusy;
    private bool _building;
    private string _nav = "Installed"; // opens on the games installed on this computer
    private string? _emuFolder; // Emulados: the platform whose games are open (null: the list of consoles)

    private static bool IsStoreGame(GameCard c) => c.Game.Source is "Steam" or "Epic" or "GOG";
    private bool EmuRoot => _nav == "Emulator" && _emuFolder is null && SearchBox.Text.Trim().Length == 0;
    private SortBy _sort = SortBy.Name;
    private bool _descending;
    private GameCard? _selected;
    private int _detailVersion;
    private List<Game> _installedGames = new();

    public DesktopWindow()
    {
        _light = DesktopTheme.IsLight();
        InitializeComponent();
        DesktopTheme.Apply(Resources, _light, false);
        _runTimer.Tick += async (_, _) => await PollRunsAsync();
        Loaded += (_, _) => { if (App.Settings.TrayOnClose) EnsureTray(); }; // the icon (and its list of recent games) is there while the window is open too
        StartDownloadWatch();
        GameUpdates.Changed += OnUpdatesChanged;
        Closed += (_, _) => GameUpdates.Changed -= OnUpdatesChanged;
    }

    // ---- Look ------------------------------------------------------------------------------------------------------------

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _mica = DesktopTheme.ApplyBackdrop(this, _light);
        DesktopTheme.Apply(Resources, _light, _mica);
        SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;
        DesktopTheme.Changed += ReapplyTheme;
    }

    /// <summary>Restyles the window after the theme changed (in the settings, or in Windows when on Automatic).</summary>
    private void ReapplyTheme()
    {
        _light = DesktopTheme.IsLight();
        _mica = DesktopTheme.ApplyBackdrop(this, _light);
        DesktopTheme.Apply(Resources, _light, _mica);
    }

    private void OnSystemPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)) return;
        Dispatcher.BeginInvoke(new Action(ReapplyTheme));
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyLayoutStyle();
        BuildNav();
        UpdateHeaders();
        ShowDetails(null);
        await RefreshAsync();
        _ = StartUpdateWatchAsync();
        Action launchBoxChanged = () => Dispatcher.BeginInvoke(new Action(() => _ = RefreshAsync())); // information or pictures of the emulated games arrived
        XenonLauncher.Core.Emulation.LaunchBox.Changed += launchBoxChanged;
        Closed += (_, _) => XenonLauncher.Core.Emulation.LaunchBox.Changed -= launchBoxChanged;
        SearchBox.Focus();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
        DesktopTheme.Changed -= ReapplyTheme;
        _scanCts?.Cancel();
        _runTimer.Stop();
        _tray?.Dispose();
        _tray = null;
    }

    // ---- Navigation pane -------------------------------------------------------------------------------------------------

    private static readonly (string Key, string Icon, string Label)[] NavItems =
    {
        ("Installed", "", "Instalados"),
        ("All", "", "Todos os jogos"),
        ("Favorites", "", "Favoritos"),
        ("-", "", "Lojas"),
        ("Steam", "", "Steam"),
        ("Epic", "", "Epic Games"),
        ("GOG", "", "GOG"),
        ("Manual", "", "Adicionados por mim"),
        ("Emulator", "\uE7FC", "Emuladores"),
        ("-", "", "Steam online"),
        ("Store", "", "Loja"),
        ("Friends", "", "Amigos"),
        ("Achievements", "🏆", "Conquistas"),
        ("Downloads", "\uE896", "Downloads"),
        ("Stats", "\uE9D2", "Estatísticas"),
        ("Media", "\uE722", "Mídias"),
    };

    private readonly Dictionary<string, TextBlock> _navCounts = new();

    private void BuildNav()
    {
        if (_nav is "Recent" or "Updates" or "Open") _nav = "Installed"; // those lists are not in the menu any more
        _building = true;
        NavList.Items.Clear();
        _navCounts.Clear();
        foreach (var (key, icon, label) in NavItems)
        {
            if (key == "-")
            {
                var heading = new TextBlock { Text = label, FontSize = 12, Margin = new Thickness(14, 14, 0, 4) };
                heading.SetResourceReference(TextBlock.ForegroundProperty, "DTextSoft"); // follows the theme when it changes
                NavList.Items.Add(new ListBoxItem { Content = heading, IsHitTestVisible = false, Focusable = false, Style = null });
                continue;
            }
            var count = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            count.SetResourceReference(TextBlock.ForegroundProperty, "DTextSoft");
            _navCounts[key] = count;
            var row = new Grid { Margin = new Thickness(14, 0, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = icon, FontFamily = char.IsSurrogate(icon[0]) ? new FontFamily("Segoe UI Emoji") : (FontFamily)FindResource("IconFont"), FontSize = 16, VerticalAlignment = VerticalAlignment.Center });
            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            Grid.SetColumn(count, 2);
            row.Children.Add(count);
            NavList.Items.Add(new ListBoxItem { Content = row, Tag = key });
        }
        TopNav.Items.Clear();
        foreach (var item in NavItems.Where(n => n.Key is not ("-" or "Steam" or "Epic" or "GOG")))
        {
            var cell = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 10, 0), ToolTip = XenonLauncher.Core.AppTexts.T(item.Label) };
            cell.Children.Add(new TextBlock { Text = item.Icon, FontFamily = char.IsSurrogate(item.Icon[0]) ? new FontFamily("Segoe UI Emoji") : (FontFamily)FindResource("IconFont"), FontSize = 17, VerticalAlignment = VerticalAlignment.Center });
            cell.Children.Add(new TextBlock { Text = XenonLauncher.Core.AppTexts.T(item.Label), FontSize = 13, Margin = new Thickness(8, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, Tag = "label" });
            var topItem = new ListBoxItem { Content = cell, Tag = item.Key, ToolTip = XenonLauncher.Core.AppTexts.T(item.Label) };
            ToolTipService.SetInitialShowDelay(topItem, 120);
            TopNav.Items.Add(topItem);
        }
        SelectNav(_nav);
        RefreshTopLabels();
        _building = false;
    }

    private void SelectNav(string key)
    {
        foreach (var item in NavList.Items.OfType<ListBoxItem>())
            if ((string?)item.Tag == key) { NavList.SelectedItem = item; break; }
        foreach (var item in TopNav.Items.OfType<ListBoxItem>())
            if ((string?)item.Tag == key) { TopNav.SelectedItem = item; return; }
    }

    /// <summary>The Steam style menu is only icons: the chosen one also shows its name (the others show it when the mouse rests on them).</summary>
    private void RefreshTopLabels()
    {
        foreach (var item in TopNav.Items.OfType<ListBoxItem>())
            if (item.Content is StackPanel panel && panel.Children.OfType<TextBlock>().FirstOrDefault(t => (t.Tag as string) == "label") is { } label)
                label.Visibility = ReferenceEquals(item, TopNav.SelectedItem) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnTopNavChanged(object sender, SelectionChangedEventArgs e)
    {
        RefreshTopLabels();
        if (_building || TopNav.SelectedItem is not ListBoxItem { Tag: string key } || key == _nav) return;
        SelectNav(key); // moves the side list too, which does the work
        if (_nav != key) OnNavChanged(NavList, e);
    }

    private void OnNavChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_building || NavList.SelectedItem is not ListBoxItem { Tag: string key }) return;
        _nav = key;
        ImageLoader.ReclaimSoon(true);
        _emuFolder = null;
        AddGameButton.Visibility = key == "Manual" ? Visibility.Visible : _layout == "Steam" ? Visibility.Hidden : Visibility.Collapsed; // Steam style keeps the space, so the top menu does not jump
        if (IsPage(key)) { ShowPage(); return; }
        ShowGames();
        ApplyView();
    }

    // ---- Library ---------------------------------------------------------------------------------------------------------

    private IEnumerable<GameCard> AllCards => _installed.Values.Concat(_missing.Values);

    private async Task RefreshAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        StatusText.Text = "Carregando a biblioteca…";
        try
        {
            _installedGames = await _library.LoadAsync();
            Reconcile(_installedGames, _installed);
            ApplyView();
            if (App.Settings.ShowNotInstalled) await LoadMissingAsync();
            else { _missing.Clear(); ApplyView(); }
            if (!_library.AnyStoreFound && _installed.Count == 0)
                EmptyText.Text = "Não encontrei Steam, Epic nem GOG neste computador.";
            _ = DownloadArtAsync();
            Action<IReadOnlyList<string>> announceUpdates = names => Say(names.Count == 1 ? $"{names[0]} tem uma atualização." : $"{names.Count} jogos têm atualização.");
            _ = GameUpdates.CheckAsync(_library, _installedGames, announceUpdates);
            _ = GameUpdates.CheckSteamAsync(_library.SteamPath, _installedGames, announceUpdates);
        }
        finally { _refreshing = false; }
    }

    private async Task LoadMissingAsync()
    {
        try
        {
            var games = await _library.LoadNotInstalledAsync(_installedGames);
            Reconcile(games, _missing);
            ApplyView();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or UnauthorizedAccessException) { }
    }

    /// <summary>Covers and wallpapers that are still missing are downloaded; the list shows them when they arrive.</summary>
    private async Task DownloadArtAsync()
    {
        try
        {
            var missing = _missing.Values.Select(c => c.Game).ToList();
            if (!await _library.DownloadArtAsync(_installedGames, missing)) return;
            _installedGames = await _library.LoadAsync();
            Reconcile(_installedGames, _installed);
            if (App.Settings.ShowNotInstalled) await LoadMissingAsync(); else ApplyView();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or UnauthorizedAccessException) { }
    }

    /// <summary>Keeps the same card for the same game (its pictures stay loaded), adds new games and drops the ones that are gone.</summary>
    private static void Reconcile(List<Game> games, Dictionary<string, GameCard> cards)
    {
        var seen = new HashSet<string>();
        foreach (var game in games)
        {
            var key = GameSorter.Key(game);
            if (!seen.Add(key)) continue;
            if (cards.TryGetValue(key, out var card)) card.Update(game);
            else cards[key] = new GameCard(game);
        }
        foreach (var gone in cards.Keys.Where(k => !seen.Contains(k)).ToList()) cards.Remove(gone);
    }

    private static bool Matches(string name, string query) =>
        CultureInfo.CurrentCulture.CompareInfo.IndexOf(name, query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    private IEnumerable<GameCard> Filtered()
    {
        IEnumerable<GameCard> cards = _nav switch
        {
            "Installed" => _installed.Values.Where(IsStoreGame),
            "Favorites" => AllCards.Where(c => c.IsFavorite),
            "Recent" => _installed.Values.Where(c => c.LastPlayed is { } p && p.Year > 2000),
            "Updates" => _installed.Values.Where(c => GameUpdates.Has(c.Game)),
            "Open" => _installed.Values.Where(c => _runs.ContainsKey(c.Key)),
            "Emulator" when EmuRoot => AllCards.Where(c => c.Game.Source == "Emulator").GroupBy(c => c.Game.Platform ?? "")
                .OrderBy(g => g.First().Game.PlatformName, StringComparer.CurrentCultureIgnoreCase)
                .Select(g => MainWindow.EmulatorFolderCard(g.Key, g.First().Game, g.Count())).ToList(),
            "Emulator" when _emuFolder is not null && SearchBox.Text.Trim().Length == 0 => AllCards.Where(c => c.Game.Source == "Emulator" && c.Game.Platform == _emuFolder),
            "Steam" or "Epic" or "GOG" or "Manual" or "Emulator" => AllCards.Where(c => c.Game.Source == _nav),
            _ => AllCards.Where(c => c.Game.Source != "Emulator"), // the emulated games have their own list (and show up in Favorites)
        };
        var query = SearchBox.Text.Trim();
        return query.Length == 0 ? cards : cards.Where(c => Matches(c.Name, query));
    }

    private static int Minutes(GameCard card) => App.Settings.PlayRecords.TryGetValue(card.Key, out var record) ? record.Minutes : 0;

    private List<GameCard> Sorted(IEnumerable<GameCard> cards)
    {
        var name = StringComparer.CurrentCultureIgnoreCase;
        IOrderedEnumerable<GameCard> ordered = _sort switch
        {
            SortBy.Store => _descending ? cards.OrderByDescending(c => c.SourceLabel, name) : cards.OrderBy(c => c.SourceLabel, name),
            SortBy.Time => _descending ? cards.OrderByDescending(Minutes) : cards.OrderBy(Minutes),
            SortBy.Last => _descending ? cards.OrderByDescending(c => c.LastPlayed ?? DateTimeOffset.MinValue) : cards.OrderBy(c => c.LastPlayed ?? DateTimeOffset.MinValue),
            _ => _descending ? cards.OrderByDescending(c => c.Name, name) : cards.OrderBy(c => c.Name, name),
        };
        return ordered.ThenBy(c => c.Name, name).ToList();
    }

    /// <summary>Rebuilds the list for the chosen item of the navigation pane, the search and the sort, keeping the selected game.</summary>
    private void ApplyView()
    {
        if (IsPage(_nav)) { UpdateCounts(); if (_nav == "Achievements") FillAchGames(); return; } // those pages are not a list of games
        var keep = _selected?.Key;
        var root = EmuRoot;
        var list = root ? Filtered().ToList() : Sorted(Filtered());
        if (_nav == "Emulator" && _emuFolder is not null && !root && SearchBox.Text.Trim().Length == 0)
            list.Insert(0, new GameCard(new Game("EmulatorFolder", "back", "‹ " + AppTexts.T("Plataformas")) { Platform = "", EmulatorName = "" })); // the way back to the consoles
        GameList.ItemsSource = list;
        if (keep is not null && list.FirstOrDefault(c => c.Key == keep) is { } same) GameList.SelectedItem = same;
        else if (_selected is not null) ShowDetails(null);

        EmptyText.Visibility = list.Count == 0 && !_refreshing ? Visibility.Visible : Visibility.Collapsed;
        if (list.Count == 0 && !EmptyText.Text.StartsWith("Não encontrei"))
            EmptyText.Text = _nav == "Manual" && SearchBox.Text.Trim().Length == 0 ? "Nenhum jogo adicionado ainda. Use \"Adicionar jogo\" na barra de cima e escolha o .exe." : "Nenhum jogo nesta lista.";

        UpdateCounts();
        var shownCount = list.Count(c => c.Game.Source != "EmulatorFolder");
        StatusText.Text = root ? (list.Count == 1 ? "1 plataforma" : $"{list.Count} plataformas") : shownCount == 1 ? "1 jogo" : $"{shownCount} jogos";
        if (_selected is not null) StatusText.Text += "   ·   1 selecionado";
    }

    private void UpdateCounts()
    {
        void Set(string key, int count) { if (_navCounts.TryGetValue(key, out var box)) box.Text = count.ToString(CultureInfo.CurrentCulture); }
        Set("All", AllCards.Count(c => c.Game.Source != "Emulator"));
        Set("Installed", _installed.Values.Count(IsStoreGame));
        Set("Favorites", AllCards.Count(c => c.IsFavorite));
        Set("Recent", _installed.Values.Count(c => c.LastPlayed is { } p && p.Year > 2000));
        Set("Updates", _installed.Values.Count(c => GameUpdates.Has(c.Game)));
        Set("Open", _installed.Values.Count(c => _runs.ContainsKey(c.Key)));
        foreach (var store in new[] { "Steam", "Epic", "GOG", "Manual", "Emulator" }) Set(store, AllCards.Count(c => c.Game.Source == store));
    }

    // ---- Command bar and sorting -----------------------------------------------------------------------------------------

    /// <summary>Adds a game that is not in any store: the person chooses its .exe (same list as the full-screen mode).</summary>
    private void OnAddGameClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Escolha o .exe do jogo",
            Filter = "Jogos e atalhos (*.exe)|*.exe",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) != true) return;

        var game = ManualProvider.Add(App.Settings.ManualGames, dialog.FileName, "");
        if (game is null)
        {
            StatusText.Text = "Esse jogo já está na lista, ou o arquivo não é um .exe válido.";
            return;
        }
        App.Store.Save(App.Settings);
        StatusText.Text = $"{game.Name} adicionado.";
        _ = RefreshAsync();
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => RefreshCurrent();

    private void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        var window = new DesktopSettingsWindow { Owner = this };
        window.ShowDialog();
        if (window.LanguageChanged) { ModeSwitch.Reload(this); return; }
        ApplyLayoutStyle();
        if (window.LibraryChanged) _ = RefreshAsync();
    }

    // ---- Notification area (tray) ----------------------------------------------------------------------------------------

    private TrayIcon? _tray;
    private bool _trayNoticeShown;

    /// <summary>Set when the window must really close (switching to the full-screen mode) instead of hiding in the tray.</summary>
    internal bool ForceClose { get; set; }

    private void EnsureTray()
    {
        if (_tray is not null) return;
        _tray = new TrayIcon("XenonLauncher");
        _tray.OpenRequested += ShowFromTray;
        _tray.MenuRequested += ShowTrayMenu;
        _tray.FullscreenRequested += () => ModeSwitch.To("Fullscreen", this);
        _tray.ExitRequested += () => { App.Exiting = true; Application.Current.Shutdown(); };
    }

    private TrayMenuWindow? _trayMenu;

    private void ShowTrayMenu(int x, int y)
    {
        try { _trayMenu?.Close(); } catch (InvalidOperationException) { }
        var entries = new List<TrayEntry>();
        foreach (var c in _installed.Values.Where(c => c.LastPlayed is { } p && p.Year > 2000 && !c.Game.NotInstalled).OrderByDescending(c => c.LastPlayed).Take(8))
        {
            var card = c;
            entries.Add(new TrayEntry(card.Name, card.Thumb ?? card.Cover, () => { if (!_runs.ContainsKey(card.Key)) PlayOrStop(card); }));
        }
        if (entries.Count > 0) entries.Add(new TrayEntry("", null, null, true));
        entries.Add(new TrayEntry(AppTexts.T("Abrir o XenonLauncher"), null, ShowFromTray));
        if (ModeSwitch.Available) entries.Add(new TrayEntry(AppTexts.T("Modo tela cheia"), null, () => ModeSwitch.To("Fullscreen", this)));
        entries.Add(new TrayEntry("", null, null, true));
        entries.Add(new TrayEntry(AppTexts.T("Sair do XenonLauncher"), null, () => { App.Exiting = true; Application.Current.Shutdown(); }));
        _trayMenu = new TrayMenuWindow(entries, _light);
        _trayMenu.ShowAt(x, y);
    }

    /// <summary>Started by Windows: the launcher waits in the tray; the window opens when the icon is clicked.</summary>
    internal void StartInTray()
    {
        new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle();
        EnsureTray();
    }

    internal void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Focus();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // The X hides the launcher in the tray; it quits for real only from the tray menu (or when Windows shuts down).
        if (!ForceClose && !App.Exiting && App.Settings.TrayOnClose)
        {
            e.Cancel = true;
            EnsureTray();
            Hide();
            if (!_trayNoticeShown)
            {
                _trayNoticeShown = true;
                _tray?.Notify("XenonLauncher", "Continua aberto na bandeja do sistema. Clique com o botão direito no ícone para sair.");
            }
            return;
        }
        base.OnClosing(e);
    }

    private void OnFullscreenClick(object sender, RoutedEventArgs e) => ModeSwitch.To("Fullscreen", this);

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (IsLoaded) ApplyView();
    }

    private void OnSortHeader(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        var chosen = Enum.Parse<SortBy>(tag);
        if (chosen == _sort) _descending = !_descending;
        else { _sort = chosen; _descending = chosen is SortBy.Time or SortBy.Last; } // time and last played: the biggest first
        UpdateHeaders();
        ApplyView();
    }

    private void UpdateHeaders()
    {
        void Set(Button button, string text, SortBy by) =>
            button.Content = _sort == by ? text + (_descending ? "  ↓" : "  ↑") : text;
        Set(HeadName, "Nome", SortBy.Name);
        Set(HeadStore, "Loja", SortBy.Store);
        Set(HeadTime, "Tempo de jogo", SortBy.Time);
        Set(HeadLast, "Último jogo", SortBy.Last);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.F5: RefreshCurrent(); e.Handled = true; break;
            case Key.F11: ModeSwitch.To("Fullscreen", this); e.Handled = true; break;
            case Key.F when Keyboard.Modifiers == ModifierKeys.Control: SearchBox.Focus(); SearchBox.SelectAll(); e.Handled = true; break;
            case Key.Escape when SearchBox.IsKeyboardFocused && SearchBox.Text.Length > 0: SearchBox.Clear(); e.Handled = true; break;
            case Key.Down when SearchBox.IsKeyboardFocused && GameList.Items.Count > 0:
                if (GameList.SelectedIndex < 0) GameList.SelectedIndex = 0;
                (GameList.ItemContainerGenerator.ContainerFromIndex(GameList.SelectedIndex) as ListBoxItem)?.Focus();
                e.Handled = true;
                break;
        }
    }

    // ---- List ------------------------------------------------------------------------------------------------------------

    private void OnGameChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GameList.SelectedItem is GameCard card) ShowDetails(card.Game.Source == "EmulatorFolder" ? null : card); // a console folder has no details: it is opened (double click, Enter)
    }

    /// <summary>Opens a console folder of the Emulados list (or goes back to the consoles); true when the item was one.</summary>
    private bool OpenEmuFolder(GameCard? card)
    {
        if (card is not { Game.Source: "EmulatorFolder" }) return false;
        var back = string.IsNullOrEmpty(card.Game.Platform);
        var from = _emuFolder;
        _emuFolder = back ? null : card.Game.Platform;
        ApplyView();
        Dispatcher.BeginInvoke(new Action(() =>
        {
            var target = back ? GameList.Items.OfType<GameCard>().FirstOrDefault(c => c.Game.Platform == from) : GameList.Items.OfType<GameCard>().Skip(1).FirstOrDefault() ?? GameList.Items.OfType<GameCard>().FirstOrDefault();
            if (target is null) return;
            GameList.SelectedItem = target;
            GameList.ScrollIntoView(target);
            (GameList.ItemContainerGenerator.ContainerFromItem(target) as ListBoxItem)?.Focus();
        }), DispatcherPriority.Loaded);
        return true;
    }

    private void OnGameDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && FindItem(source) is not null)
        {
            if (OpenEmuFolder(GameList.SelectedItem as GameCard)) return;
            if (_selected is { } card) PlayOrStop(card);
        }
    }

    private static ListBoxItem? FindItem(DependencyObject? element)
    {
        while (element is not null && element is not ListBoxItem) element = VisualTreeHelper.GetParent(element);
        return element as ListBoxItem;
    }

    private void OnGameKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && OpenEmuFolder(GameList.SelectedItem as GameCard)) e.Handled = true;
        else if ((e.Key == Key.Back || e.Key == Key.Escape) && _nav == "Emulator" && _emuFolder is not null) { OpenEmuFolder(new GameCard(new Game("EmulatorFolder", "back", "") { Platform = "" })); e.Handled = true; }
        else if (e.Key == Key.Enter && _selected is { } card) { PlayOrStop(card); e.Handled = true; }
        else if (e.Key == Key.Up && GameList.SelectedIndex == 0) { SearchBox.Focus(); e.Handled = true; }
    }

    // ---- Details pane ----------------------------------------------------------------------------------------------------

    private async void ShowDetails(GameCard? card)
    {
        _selected = card;
        var version = ++_detailVersion;
        HeroPanel.DataContext = card;
        SyncLayout();
        if (card is null)
        {
            DetailsContent.Visibility = Visibility.Collapsed;
            DetailsEmpty.Visibility = Visibility.Visible;
            return;
        }
        card.EnsureCoverLoaded();
        card.EnsureWideLoaded();
        DetailsContent.DataContext = card;
        DetailsContent.Visibility = Visibility.Visible;
        DetailsEmpty.Visibility = Visibility.Collapsed;
        DetailsContent.ScrollToTop();

        InfoTime.Text = card.TimeText.Length == 0 ? "—" : card.TimeText;
        InfoLast.Text = card.LastPlayedText;
        InfoDeveloper.Text = "—";
        InfoRelease.Text = "—";
        InfoGenres.Text = "—";
        InfoDescription.Text = "";
        UpdateButtons();
        _ = EnsureAchCountAsync(card);
        StatusText.Text = StatusText.Text.Split("   ·")[0] + "   ·   1 selecionado";

        var details = await _library.DetailsAsync(card.Game);
        if (version != _detailVersion) return;
        if (!string.IsNullOrWhiteSpace(details.Developer)) InfoDeveloper.Text = details.Developer;
        if (!string.IsNullOrWhiteSpace(details.ReleaseDate)) InfoRelease.Text = details.ReleaseDate;
        if (details.Genres.Count > 0) InfoGenres.Text = string.Join(", ", details.Genres);
        if (!string.IsNullOrWhiteSpace(details.Description)) InfoDescription.Text = details.Description;
        if (details.PlaytimeMinutes is { } minutes && minutes > 0 && card.TimeText.Length == 0)
            InfoTime.Text = minutes < 60 ? $"{minutes} min" : $"{minutes / 60.0:0.#} h";
    }

    /// <summary>A game got (or lost) a pending update: the rows, the banner of the details and the Update button follow.</summary>
    private void OnUpdatesChanged()
    {
        foreach (var card in _installed.Values) card.RefreshUpdate();
        UpdateButtons();
        if (_nav == "Updates") ApplyView(); else UpdateCounts();
    }

    /// <summary>The games this window opened are marked as open in the lists (a green dot, and "Aberto" in the table).</summary>
    private void SyncRunState()
    {
        foreach (var c in AllCards.Concat(_installed.Values).Distinct())
            c.SetRunState(_runs.ContainsKey(c.Key), false);
    }

    private void UpdateButtons()
    {
        SyncRunState();
        if (_selected is not { } card) return;
        PlayButton.Content = _runs.TryGetValue(card.Key, out var run)
            ? (run.Stopping ? "Parando…" : run.Running ? "Parar" : DateTime.UtcNow - run.Started > TimeSpan.FromSeconds(8) ? "Forçar fechamento" : "Iniciando…")
            : card.Game.NotInstalled ? "Instalar" : "Jogar";
        FavIcon.Text = card.IsFavorite ? "" : ""; // filled star / outline star
        FavIcon.Foreground = card.IsFavorite ? (Brush)FindResource("DAccent") : (Brush)FindResource("DText");
        FolderButton.IsEnabled = !card.Game.NotInstalled && InstallFolder(card.Game) is not null;
        UpdateGameButton.Visibility = !card.Game.NotInstalled && GameUpdates.Has(card.Game) ? Visibility.Visible : Visibility.Collapsed;
        UninstallButton.Visibility = CanUninstall(card.Game) ? Visibility.Visible : Visibility.Collapsed;
        UninstallButton.ToolTip = AppTexts.T(card.Game.Source == "Manual" ? "Remover da lista" : "Desinstalar");
    }

    private static string? InstallFolder(Game game)
    {
        var folder = game.InstallPath ?? (game.ExecutablePath is null ? null : System.IO.Path.GetDirectoryName(game.ExecutablePath));
        return folder is not null && Directory.Exists(folder) ? folder : null;
    }

    private void OnFavoriteClick(object sender, RoutedEventArgs e)
    {
        if (_selected is not { } card) return;
        var favorites = App.Settings.Favorites;
        if (!favorites.Remove(card.Key)) favorites.Add(card.Key);
        App.Store.Save(App.Settings);
        card.RaiseFavorite();
        UpdateButtons();
        UpdateCounts();
        if (_nav == "Favorites") ApplyView();
    }

    private void OnStoreClick(object sender, RoutedEventArgs e)
    {
        if (_selected is not { } card) return;
        OpenShell(GameInfo.StoreUrl(card.Game), GameInfo.StoreWebUrl(card.Game));
    }

    private void OnFolderClick(object sender, RoutedEventArgs e)
    {
        if (_selected is { } card && InstallFolder(card.Game) is { } folder) OpenShell(folder, null);
    }

    private void OpenShell(string target, string? fallback)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            if (fallback is null || fallback == target) { StatusText.Text = "Não consegui abrir."; return; }
            OpenShell(fallback, null);
        }
    }

    // ---- Play / stop -----------------------------------------------------------------------------------------------------

    private void OnPlayClick(object sender, RoutedEventArgs e)
    {
        if (_selected is { } card) PlayOrStop(card);
    }

    private void PlayOrStop(GameCard card)
    {
        if (_runs.TryGetValue(card.Key, out var run))
        {
            if (run.Running && !run.Stopping) _ = StopAsync(run);
            else if (!run.Running && !run.Stopping) _ = ForceStopAsync(run);
            return;
        }
        if (card.Game.NotInstalled) { Install(card); return; }
        try
        {
            _library.Launch(card.Game, App.Settings.LaunchOptions.GetValueOrDefault(card.Key));
            var records = App.Settings.PlayRecords;
            if (!records.TryGetValue(card.Key, out var record)) records[card.Key] = record = new PlayRecord();
            record.LastPlayed = DateTimeOffset.Now;
            App.Store.Save(App.Settings);
            card.MarkPlayed();
            UpdateCounts();
            if (_selected == card) InfoLast.Text = card.LastPlayedText;
            StatusText.Text = $"Abrindo {card.Name}…";
            TrackRun(card);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            StatusText.Text = $"Não consegui abrir {card.Name}.";
        }
    }

    /// <summary>Steam installs from its own client; for the other stores the game's page opens in the store.</summary>
    private void Install(GameCard card) => InstallHere(card);

    private void TrackRun(GameCard card)
    {
        var folder = ProcessScope.Resolve(card.Game);
        if (folder is null) return; // without its folder the launcher cannot tell when the game is open
        _runs[card.Key] = new Run { Card = card, Folder = folder };
        UpdateButtons();
        _runTimer.Start();
    }

    private async Task ForceStopAsync(Run run)
    {
        if (run.Stopping) return;
        run.Stopping = true;
        UpdateButtons();
        var folder = run.Folder;
        await Task.Run(() => MainWindow.KillAll(folder));
        _runs.Remove(run.Card.Key);
        UpdateButtons();
        StatusText.Text = $"{run.Card.Name} foi fechado à força.";
    }

    private async Task StopAsync(Run run)
    {
        if (run.Stopping) return;
        run.Stopping = true;
        UpdateButtons();
        try
        {
            await Task.Run(() =>
            {
                var processes = MainWindow.FindProcesses(run.Folder);
                foreach (var p in processes) { try { p.CloseMainWindow(); } catch { } }
                foreach (var p in processes) { try { if (!p.WaitForExit(3000)) p.Kill(entireProcessTree: true); } catch { } }
                foreach (var p in processes) p.Dispose();
            });
        }
        catch { StatusText.Text = $"Não consegui fechar {run.Card.Name}."; }
        run.Stopping = false;
        UpdateButtons();
    }

    private async Task PollRunsAsync()
    {
        if (_runBusy) return;
        _runBusy = true;
        try
        {
            var snapshot = _runs.Values.ToList();
            if (snapshot.Count == 0) { _runTimer.Stop(); return; }
            var folders = snapshot.Select(r => r.Folder).Distinct().ToList();
            var open = await Task.Run(() => MainWindow.FoldersOpen(folders));
            var closed = false;
            foreach (var run in snapshot)
            {
                if (!_runs.ContainsKey(run.Card.Key)) continue;
                if (open[run.Folder]) { run.Misses = 0; run.Running = true; continue; }
                if (run.Running)
                {
                    if (++run.Misses < 2) continue;
                    _runs.Remove(run.Card.Key);
                    closed = true;
                    PlayLog.Finish(run.Card, run.Started); // the minutes this session lasted
                }
                else if (DateTime.UtcNow - run.Started > TimeSpan.FromSeconds(45)) // it never opened: close what is left of it
                {
                    _runs.Remove(run.Card.Key);
                    var leftover = run.Folder;
                    _ = Task.Run(() => MainWindow.KillAll(leftover));
                    StatusText.Text = $"{run.Card.Name} não abriu. Encerrei o que ficou travado.";
                }
            }
            UpdateButtons();
            if (_nav == "Open") ApplyView(); else UpdateCounts();
            if (closed)
            {
                Activate(); // the game closed: back to the launcher
                _ = RefreshAsync(); // new last-played and play time
            }
            if (_runs.Count == 0) _runTimer.Stop();
        }
        finally { _runBusy = false; }
    }
}
