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
        ("", "Todas as lojas"), ("Steam", "Steam"), ("Epic", "Epic Games Store"), ("GOG", "GOG"), ("Manual", "Adicionados por mim"),
    };

    private readonly LibraryService _library = new();
    private readonly Gamepad _pad = new();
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

    public MainWindow()
    {
        InitializeComponent();
        // The grid scrolls itself with room around the focused tile (the default scroll puts it flush against the edge and its zoom gets cut).
        LibraryGrid.RequestBringIntoView += (_, e) => e.Handled = true;
        _clock.Tick += (_, _) => UpdateClock();
        _hintTimer.Tick += (_, _) => { _hintTimer.Stop(); ShowHints(); };
        _pad.ButtonPressed += OnPad;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _sort = App.Settings.LibrarySort switch { "Name" => SortMode.Name, "Size" => SortMode.Size, _ => SortMode.Recent };
        ApplyLook();
        ShowHints();
        _clock.Start();
        _pad.Start();
        if (XboxMode.Active) XboxMode.Log("XenonLauncher aberto pelo Modo Xbox.");
        ShowPage("Home");
        _ = InitPanelsAsync();
        await RefreshAsync();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _clock.Stop();
        _pad.Dispose();
    }

    // ---- Pages ---------------------------------------------------------------------------------

    private void ShowPage(string page)
    {
        ClosePanel(false);
        CloseDetails(false);
        CloseSettings(false);
        _page = page;
        HomePage.Visibility = page == "Home" ? Visibility.Visible : Visibility.Collapsed;
        LibraryPage.Visibility = page == "Library" ? Visibility.Visible : Visibility.Collapsed;
        NavHome.IsChecked = page == "Home";
        NavLibrary.IsChecked = page == "Library";
        if (page == "Library") ApplyLibraryView();
        Dispatcher.BeginInvoke(new Action(FocusContent), DispatcherPriority.Loaded);
    }

    private void OnNavClick(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string page }) ShowPage(page);
    }

    private void FocusContent()
    {
        UIElement? target = _page == "Home" ? (HeroButton.Visibility == Visibility.Visible ? HeroButton : null) : (_tab switch
        {
            "Installed" => TabInstalled,
            "Recent" => TabRecent,
            "Steam" => TabSteam,
            "Epic" => TabEpic,
            "GOG" => TabGog,
            _ => TabFavorites,
        });
        (target ?? (_page == "Home" ? NavHome : NavLibrary)).Focus();
    }

    // ---- Library data -----------------------------------------------------------------------------

    private async Task RefreshAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            var games = await _library.LoadAsync();
            Reconcile(games);
            Rebuild();
            TrackLibrary();
            _ = RefreshNotInstalledAsync();
            if (!_library.AnyStoreFound && games.Count == 0)
                EmptyText.Text = "Não encontrei Steam, Epic nem GOG neste computador.";

            // Covers for Epic, GOG and added games come from the web: when something new was saved, load the list again.
            if (await _library.DownloadMissingArtAsync(games))
            {
                Reconcile(await _library.LoadAsync());
                Rebuild();
                _notes.Add("Capas atualizadas", "Baixei imagens novas para a sua biblioteca.", "\uE91B");
                UpdateBell();
            }
        }
        finally { _refreshing = false; }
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
    }

    private IEnumerable<GameCard> ByRecent() =>
        _all.OrderByDescending(c => c.LastPlayed ?? DateTimeOffset.MinValue).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase);

    private void Rebuild()
    {
        var recent = ByRecent().ToList();

        // Home: the last game played fills the big card; the next ones go to the side list and to the row below.
        var hero = recent.FirstOrDefault();
        SetHero(hero);
        var next = recent.Skip(1).Take(3).ToList();
        foreach (var c in next) c.EnsureCoverLoaded();
        NextList.ItemsSource = next;
        var row = recent.Take(14).ToList();
        RecentRow.ItemsSource = row;

        if (_page == "Library") ApplyLibraryView();
    }

    private void SetHero(GameCard? card)
    {
        if (_hero is not null) _hero.PropertyChanged -= OnHeroChanged;
        _hero = card;
        HeroButton.Visibility = card is null ? Visibility.Collapsed : Visibility.Visible;
        HeroEmpty.Visibility = card is null ? Visibility.Visible : Visibility.Collapsed;
        if (card is null) return;
        card.PropertyChanged += OnHeroChanged;
        card.EnsureWideLoaded();
        card.EnsureCoverLoaded();
        HeroTitle.Text = card.Name;
        HeroAction.Text = card.LastPlayed is null ? "Jogar" : "Voltar a jogar";
        HeroImage.Source = card.Wide ?? card.Cover;
    }

    private void OnHeroChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is GameCard card && e.PropertyName is nameof(GameCard.Wide) or nameof(GameCard.Cover)) HeroImage.Source = card.Wide ?? card.Cover;
    }

    // ---- Library page -----------------------------------------------------------------------------

    private void OnTabClick(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string tab }) SelectTab(tab);
    }

    private void SelectTab(string tab)
    {
        _tab = tab;
        ApplyLibraryView();
    }

    private void ApplyLibraryView()
    {
        TabInstalled.IsChecked = _tab == "Installed";
        TabRecent.IsChecked = _tab == "Recent";
        TabFavorites.IsChecked = _tab == "Favorites";
        TabSteam.IsChecked = _tab == "Steam";
        TabEpic.IsChecked = _tab == "Epic";
        TabGog.IsChecked = _tab == "GOG";
        TabSteam.Visibility = TabEpic.Visibility = Visibility.Visible;
        TabGog.Visibility = GogTabVisible() ? Visibility.Visible : Visibility.Collapsed;
        if (_tab == "GOG" && !GogTabVisible()) _tab = "Installed";
        var recentView = _tab == "Recent";
        Toolbar.Visibility = Visibility.Visible;
        FilterButton.Visibility = recentView || IsStoreTab(_tab) ? Visibility.Collapsed : Visibility.Visible;
        SortButton.Visibility = recentView ? Visibility.Collapsed : Visibility.Visible;
        LibraryGrid.Visibility = recentView ? Visibility.Collapsed : Visibility.Visible;
        RecentList.Visibility = recentView ? Visibility.Visible : Visibility.Collapsed;
        FilterText.Text = Filters[_filter].Label;
        SortText.Text = SortNames[(int)_sort];

        if (recentView)
        {
            var played = ByRecent().Where(c => c.LastPlayed is { } t && t.Year > 2000).ToList();
            BuildRecentList(played);
            CountText.Text = Count(played.Count);
            LibraryEmpty.Visibility = played.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            LibraryEmpty.Text = "Você ainda não jogou nada por aqui.";
            return;
        }

        IEnumerable<GameCard> items = _all;
        if (_tab == "Favorites") items = items.Where(c => c.IsFavorite);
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
        LibraryEmpty.Text = IsStoreTab(_tab) ? NotInstalledEmptyText(_tab) : _tab == "Favorites" ? "Nenhum favorito ainda. Aperte Y sobre um jogo para favoritar." : "Nenhum jogo aqui.";
    }

    // The grid shows the games in chunks: building hundreds of tiles at once made the tabs slow and the controller laggy.
    private const int GridChunk = 36;
    private readonly System.Collections.ObjectModel.ObservableCollection<GameCard> _gridItems = new();
    private List<GameCard> _gridAll = new();
    private string _gridSig = "";

    private void SetGrid(List<GameCard> shown)
    {
        var sig = _tab + "|" + string.Join(",", shown.Select(c => c.Key));
        if (LibraryGrid.ItemsSource is null) LibraryGrid.ItemsSource = _gridItems;
        if (sig == _gridSig) return; // nothing changed: keep the tiles (and the focus) as they are
        var sameTab = _gridSig.StartsWith(_tab + "|", StringComparison.Ordinal);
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

    private void OnLibraryScroll(object sender, ScrollChangedEventArgs e)
    {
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
        if (sender is FrameworkElement { DataContext: GameCard card }) card.EnsureCoverLoaded();
    }

    private void OnItemFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: GameCard card }) { _focused = card; GrowGrid(card); }
        if (sender is FrameworkElement fe) KeepInView(fe);
    }

    // Horizontal row: scroll so the focused tile (plus ring and zoom) is never cut by the window edge.
    private void KeepInView(FrameworkElement item)
    {
        if (item.IsDescendantOf(LibraryGrid))
        {
            var top = item.TransformToAncestor(LibraryScroll).Transform(new Point(0, 0)).Y;
            var bottom = top + item.ActualHeight;
            const double padTop = 44, padBottom = 100; // the button hints sit over the bottom edge
            var height = LibraryScroll.ViewportHeight;
            if (top < padTop) LibraryScroll.ScrollToVerticalOffset(Math.Max(0, LibraryScroll.VerticalOffset + top - padTop));
            else if (bottom > height - padBottom) LibraryScroll.ScrollToVerticalOffset(LibraryScroll.VerticalOffset + bottom - (height - padBottom));
            return;
        }
        var scroll = item.IsDescendantOf(RecentRow) ? RecentScroll : item.IsDescendantOf(GalleryRow) ? GalleryScroll : null;
        if (scroll is null) return;
        var left = item.TransformToAncestor(scroll).Transform(new Point(0, 0)).X;
        var right = left + item.ActualWidth;
        const double pad = 50;
        var view = scroll.ViewportWidth;
        if (left < pad) scroll.ScrollToHorizontalOffset(Math.Max(0, scroll.HorizontalOffset + left - pad));
        else if (right > view - pad) scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset + right - (view - pad));
    }

    private void OnHeroClick(object sender, RoutedEventArgs e)
    {
        if (_hero is not null) OpenDetails(_hero);
    }

    private void OnRowClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: GameCard card }) OpenDetails(card);
    }

    private void Play(GameCard card)
    {
        if (card.Game.NotInstalled) { InstallGame(card); return; }
        try
        {
            _library.Launch(card.Game);
            var records = App.Settings.PlayRecords;
            if (!records.TryGetValue(card.Key, out var record)) records[card.Key] = record = new PlayRecord();
            record.LastPlayed = DateTimeOffset.Now;
            App.Store.Save(App.Settings);
            Say($"Abrindo {card.Name}…");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Say($"Não consegui abrir {card.Name}.");
        }
    }

    private void ToggleFavorite()
    {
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
        switch (e.Key)
        {
            case Key.Escape or Key.Back: GoBack(); e.Handled = true; break;
            case Key.F5: _ = RefreshAsync(); e.Handled = true; break;
            case Key.F: ToggleFavorite(); e.Handled = true; break;
            case Key.P: PlayFocused(); e.Handled = true; break;
            case Key.F9: TogglePanel("Power"); e.Handled = true; break;
            case Key.PageUp: StepTab(-1); e.Handled = true; break;
            case Key.PageDown: StepTab(+1); e.Handled = true; break;
        }
    }

    private void GoBack()
    {
        if (_panel is not null) { ClosePanel(); return; }
        if (SettingsPage.Visibility == Visibility.Visible) { CloseSettings(); return; }
        if (_detail is not null) { CloseDetails(); return; }
        if (_page == "Library") ShowPage("Home");
    }

    private void StepTab(int delta)
    {
        if (_page != "Library") return;
        var tabs = new List<string> { "Installed", "Recent", "Favorites", "Steam", "Epic" };
        if (GogTabVisible()) tabs.Add("GOG");
        SelectTab(tabs[(Math.Max(0, tabs.IndexOf(_tab)) + delta + tabs.Count) % tabs.Count]);
    }

    private void OnPad(GamepadButton button)
    {
        if (!IsActive) return; // a game in front keeps its own controller input
        Dispatcher.BeginInvoke(new Action(() =>
        {
            switch (button)
            {
                case GamepadButton.Up: Move(FocusNavigationDirection.Up); break;
                case GamepadButton.Down: Move(FocusNavigationDirection.Down); break;
                case GamepadButton.Left: Move(FocusNavigationDirection.Left); break;
                case GamepadButton.Right: Move(FocusNavigationDirection.Right); break;
                case GamepadButton.A: Press(); break;
                case GamepadButton.B: GoBack(); break;
                case GamepadButton.Y: ToggleFavorite(); break;
                case GamepadButton.Start: PlayFocused(); break;
                case GamepadButton.Select: TogglePanel("Power"); break;
                case GamepadButton.X: _ = RefreshAsync(); break;
                case GamepadButton.LeftShoulder: if (SettingsPage.Visibility != Visibility.Visible) StepTab(-1); break;
                case GamepadButton.RightShoulder: if (SettingsPage.Visibility != Visibility.Visible) StepTab(+1); break;
            }
        }));
    }

    private void Move(FocusNavigationDirection direction)
    {
        if (Keyboard.FocusedElement is UIElement current) current.MoveFocus(new TraversalRequest(direction));
        else FocusContent();
    }

    private static void Press()
    {
        switch (Keyboard.FocusedElement)
        {
            case ToggleButton toggle: toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); break;
            case Button button: button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); break;
        }
    }
}
