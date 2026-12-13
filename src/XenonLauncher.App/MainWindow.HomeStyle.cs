using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace XenonLauncher.App;

// The look of the full-screen Home (Configurações > Aparência > Visual da tela inicial):
//   Classic: the game in focus fills the screen with a big title (the original Home; the dock floats at the bottom).
//   Hub:     icon rail on the left, a big card of the game, cards of achievements and of the week, and the recent games below.
//   Console: page tabs on top, a shelf of games where the one in focus grows, its name below and info cards at the bottom.
// All three share the same data (the hero, the Recentes row, the pages); this file only moves things and builds the extra panels.
public partial class MainWindow
{
    private static readonly string[] HomeLooks = { "Classic", "Hub", "Console" };

    private static string HomeLookName(string look) => look switch { "Hub" => "Hub", "Console" => "Console", _ => "Clássico" };

    private string _appliedLook = "";
    private bool _hubBuilt, _consoleBuilt, _panelsQueued;
    private DataTemplate? _classicTemplate, _shelfTemplate;
    private Brush? _dockBackground;
    private Thickness _dockBorder;
    private System.Windows.Media.Effects.Effect? _dockEffect;

    // Hub
    private Image? _hubArt, _hubLogo;
    private TextBlock? _hubTitle, _hubMeta;
    private Grid? _hubAchBody, _hubWeekBody;
    // Console
    private TextBlock? _conTitle, _conMeta;
    private Image? _conLogo;
    private Grid? _conLiveBody, _conAchBody, _conNewsBody;
    private string _newsKey = "";

    private bool NewLook => Cfg.HomeLook != "Classic";

    /// <summary>The games that are open or paused share the start of Recentes in the Hub and Console looks (they have no strip of their own).</summary>
    private bool InRowPlace => Cfg.QuickResumePlace == "Row" || NewLook;

    // ---- Brushes and small builders ----------------------------------------------------------------------------------

    private static Brush Hex(string color) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));

    private static LinearGradientBrush Grad(Point from, Point to, params (double At, string Color)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = from, EndPoint = to };
        foreach (var (at, color) in stops) brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(color), at));
        return brush;
    }

    private static TextBlock Tx(string text, double size, string color = "#FFFFFF", FontWeight? weight = null, bool translate = true) => new()
    {
        Text = translate ? XenonLauncher.Core.AppTexts.T(text) : text,
        FontSize = size,
        FontWeight = weight ?? FontWeights.Normal,
        Foreground = Hex(color),
    };

    private static string HoursText(int minutes) => minutes < 60 ? $"{minutes} min" : (minutes / 60.0).ToString("0.#", CultureInfo.CurrentCulture) + " h";

    private static string DayLetter(DateTime day)
    {
        try { var culture = new CultureInfo(XenonLauncher.Core.Loc.Language); return culture.DateTimeFormat.GetAbbreviatedDayName(day.DayOfWeek)[..1].ToUpper(culture); }
        catch (Exception) { return day.DayOfWeek.ToString()[..1]; }
    }

    /// <summary>A card of the Home panels: a title and a body that is filled (and refilled) by code.</summary>
    private static Border HomeCard(string title, out Grid body)
    {
        body = new Grid { Margin = new Thickness(30, 72, 30, 22) };
        var root = new Grid();
        root.Children.Add(Tx(title, 24, "#FFFFFF", FontWeights.SemiBold));
        ((TextBlock)root.Children[0]).Margin = new Thickness(30, 24, 30, 0);
        ((TextBlock)root.Children[0]).VerticalAlignment = VerticalAlignment.Top;
        root.Children.Add(body);
        return new Border { CornerRadius = new CornerRadius(26), Background = Hex("#E00E121B"), BorderBrush = Hex("#14FFFFFF"), BorderThickness = new Thickness(1), Child = root };
    }

    /// <summary>A circle that fills up: the track, the arc (starting at the top) and a text in the middle.</summary>
    private UIElement ProgressRing(double size, double thickness, double fraction, string centerText, double centerSize)
    {
        var grid = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        grid.Children.Add(new Ellipse { Stroke = Hex("#24FFFFFF"), StrokeThickness = thickness });
        fraction = Math.Clamp(fraction, 0, 1);
        if (fraction > 0)
        {
            var circumference = Math.PI * (size - thickness);
            var arc = new Ellipse
            {
                StrokeThickness = thickness,
                StrokeDashCap = PenLineCap.Round,
                StrokeDashArray = new DoubleCollection { Math.Max(0.01, fraction * circumference / thickness - (fraction < 1 ? 0.6 : 0)), 1000 },
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new RotateTransform(-90),
            };
            arc.SetResourceReference(Shape.StrokeProperty, "AccentBrush");
            grid.Children.Add(arc);
        }
        var text = Tx(centerText, centerSize, "#FFFFFF", FontWeights.Bold, false);
        text.HorizontalAlignment = HorizontalAlignment.Center;
        text.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(text);
        return grid;
    }

    // ---- Applying a look ---------------------------------------------------------------------------------------------

    private void ApplyHomeStyle()
    {
        var look = Cfg.HomeLook;
        if (look == _appliedLook) return;
        var first = _appliedLook.Length == 0;
        _appliedLook = look;
        var hub = look == "Hub";
        var console = look == "Console";
        var classic = !hub && !console;

        if (first)
        {
            _classicTemplate = RecentRow.ItemTemplate;
            _dockBackground = Dock.Background; _dockBorder = Dock.BorderThickness; _dockEffect = Dock.Effect;
        }

        // The art and the shades behind the Home.
        ClassicShade.Visibility = classic ? Visibility.Visible : Visibility.Collapsed;
        HeroInfo.Visibility = classic ? Visibility.Visible : Visibility.Collapsed;
        HeroImage.Visibility = hub ? Visibility.Collapsed : Visibility.Visible; // the Hub shows the art only inside its card
        StyleShade.Visibility = console ? Visibility.Visible : Visibility.Collapsed;
        if (console)
            StyleShade.Fill = Grad(new Point(0, 0), new Point(0, 1), (0, "#B805080E"), (0.3, "#2605080E"), (0.52, "#1A05080E"), (0.74, "#DB05080E"), (1, "#FF05080E"));
        BottomFade.Visibility = classic ? Visibility.Visible : Visibility.Collapsed;
        if (hub) EnsureHub();
        if (console) EnsureConsole();
        HubHost.Visibility = hub ? Visibility.Visible : Visibility.Collapsed;
        ConsoleHost.Visibility = console ? Visibility.Visible : Visibility.Collapsed;

        StyleNav(look);

        // The other pages leave room for the rail (Hub) or no longer need room for the dock (Console).
        var pages = hub ? new Thickness(210, 0, 80, 96) : console ? new Thickness(80, 0, 80, 96) : new Thickness(80, 0, 80, 176);
        LibraryPage.Margin = StorePage.Margin = FriendsPage.Margin = AchPage.Margin = pages;

        // Row of recent games.
        if (console)
        {
            _shelfTemplate ??= MakeShelfTemplate();
            RecentRow.ItemTemplate = _shelfTemplate;
            RecentStack.VerticalAlignment = VerticalAlignment.Top;
            RecentStack.Margin = new Thickness(-12, 150, 0, 0);
            RecentLabel.Visibility = Visibility.Collapsed;
            RecentScroll.Height = 270;
        }
        else
        {
            if (_classicTemplate is not null) RecentRow.ItemTemplate = _classicTemplate;
            RecentStack.VerticalAlignment = VerticalAlignment.Bottom;
            RecentStack.Margin = hub ? new Thickness(94, 0, 0, 64) : new Thickness(0, 0, 0, 196); // the Hub is refined by FitHub
            RecentLabel.Visibility = Visibility.Visible;
            RecentScroll.ClearValue(HeightProperty);
            RecentRow.Resources["TileSize"] = hub ? 170d : 220d;
            if (!hub) HubHost.Margin = new Thickness(0);
        }

        if (first) HomePage.SizeChanged += (_, _) => FitHub();
        FitHub();
        _shelfSig = "\u0000";
        RefreshOpenShelf();
        _homeSig = "";
        if (_all.Count > 0) Rebuild();
        SyncHeroLayers();
        RefreshHomePanels();
        Dispatcher.BeginInvoke(new Action(() => { if (_page == "Home" && _detail is null && SettingsPage.Visibility != Visibility.Visible) FocusContent(); }), DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Hub: sizes the row of recent games after the height of the screen (in layout units, which depend on the screen and on "Escala da interface")
    /// and gives the rest of the height to the game card and the cards beside it, so it looks right at any scale and resolution.
    /// </summary>
    private void FitHub()
    {
        if (Cfg.HomeLook != "Hub") return;
        var height = HomePage.ActualHeight;
        if (height < 200) return;
        var tile = Math.Clamp(Math.Round(height * 0.157), 130, 260); // 170 on the design height of 1080
        RecentRow.Resources["TileSize"] = tile;
        RecentStack.Margin = new Thickness(94, 0, 0, 64);
        HubHost.Margin = new Thickness(190, 130, 80, 64 + tile + 132 + 30);
    }

    /// <summary>The pages of the dock: a vertical rail of icons (Hub), text tabs at the top (Console) or the floating dock (Classic).</summary>
    private void StyleNav(string look)
    {
        var hub = look == "Hub";
        var console = look == "Console";
        DockItems.Orientation = hub ? Orientation.Vertical : Orientation.Horizontal;
        if (hub)
        {
            Dock.HorizontalAlignment = HorizontalAlignment.Left; Dock.VerticalAlignment = VerticalAlignment.Center;
            Dock.Margin = new Thickness(36, 0, 0, 0); Dock.Padding = new Thickness(10);
            Dock.Background = _dockBackground; Dock.BorderThickness = _dockBorder; Dock.Effect = _dockEffect;
        }
        else if (console)
        {
            Dock.HorizontalAlignment = HorizontalAlignment.Left; Dock.VerticalAlignment = VerticalAlignment.Top;
            Dock.Margin = new Thickness(150, 26, 0, 0); Dock.Padding = new Thickness(0);
            Dock.Background = Brushes.Transparent; Dock.BorderThickness = new Thickness(0); Dock.Effect = null;
        }
        else
        {
            Dock.HorizontalAlignment = HorizontalAlignment.Center; Dock.VerticalAlignment = VerticalAlignment.Bottom;
            Dock.Margin = new Thickness(0, 0, 0, 74); Dock.Padding = new Thickness(10);
            Dock.Background = _dockBackground; Dock.BorderThickness = _dockBorder; Dock.Effect = _dockEffect;
        }
        LogoMark.Visibility = LogoText.Visibility = console ? Visibility.Collapsed : Visibility.Visible; // the tabs take the place of the logo

        foreach (var button in new[] { NavHome, NavLibrary, NavSearch, NavStore, NavFriends, NavAch })
        {
            if (button.Content is not StackPanel items) continue;
            button.Style = (Style)FindResource(console ? "NavText" : "NavIcon");
            foreach (var child in items.Children)
            {
                if (child is Ico icon)
                {
                    if (console) icon.Visibility = Visibility.Collapsed; else icon.ClearValue(VisibilityProperty);
                }
                else if (child is TextBlock label)
                    label.Style = (Style)FindResource(console ? "DockLabelTab" : hub ? "DockLabelHidden" : "DockLabel");
            }
        }
    }

    /// <summary>The Console tile (square, the one in focus grows) with the same events as the Classic tile of the row.</summary>
    private DataTemplate MakeShelfTemplate()
    {
        var tile = new FrameworkElementFactory(typeof(Button));
        tile.SetValue(StyleProperty, (Style)FindResource("ShelfTile"));
        tile.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler(OnRowClick));
        tile.AddHandler(FrameworkElement.LoadedEvent, new RoutedEventHandler(OnCardLoaded));
        tile.AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnItemFocus));
        return new DataTemplate { VisualTree = tile };
    }

    // ---- The game in focus, copied to the panels of the looks -------------------------------------------------------------

    private void SyncHeroLayers()
    {
        if (_hubArt is not null) _hubArt.Source = HeroImage.Source;
        if (_hubLogo is not null) { _hubLogo.Source = HeroLogo.Source; _hubLogo.Visibility = HeroLogo.Source is null ? Visibility.Collapsed : Visibility.Visible; }
        var showName = HeroLogo.Source is null && _hero?.LogoPending != true; // the name waits while the logo of the game is being read
        if (_hubTitle is not null) { _hubTitle.Text = _hero?.Name ?? ""; _hubTitle.Visibility = showName ? Visibility.Visible : Visibility.Collapsed; }
        if (_hubMeta is not null) _hubMeta.Text = HeroMeta.Text;
        var hasLogo = HeroLogo.Source is not null; // the logo of the game replaces its name, like in the Classic Home
        if (_conLogo is not null) { _conLogo.Source = HeroLogo.Source; _conLogo.Visibility = hasLogo ? Visibility.Visible : Visibility.Collapsed; }
        if (_conTitle is not null) { _conTitle.Text = _hero?.Name ?? ""; _conTitle.Visibility = showName ? Visibility.Visible : Visibility.Collapsed; }
        if (_conMeta is not null) _conMeta.Text = HeroMeta.Text;
        if (_conAchBody is not null && Cfg.HomeLook == "Console") { Fill(_conAchBody, HeroAchBody()); LoadNews(false); }
        if (_hubAchBody is not null && Cfg.HomeLook == "Hub") Fill(_hubAchBody, HeroAchBody(true));
    }

    private static void Fill(Grid? body, UIElement content)
    {
        if (body is null) return;
        body.Children.Clear();
        body.Children.Add(content);
    }

    /// <summary>Achievements of the game in focus: how many are unlocked, a bar and the percentage.</summary>
    private UIElement HeroAchBody(bool ring = false)
    {
        var card = _hero;
        if (card is not null && SnapshotAch().TryGetValue(card.Key, out var k) && k.Total > 0)
        {
            var fraction = (double)k.Unlocked / k.Total;
            var detail = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            if (ring)
            {
                detail.Children.Add(Tx($"{k.Unlocked:N0} / {k.Total:N0}", 34, "#FFFFFF", FontWeights.Bold, false));
                detail.Children.Add(Tx(k.Unlocked == 1 ? "conquista desbloqueada" : "conquistas desbloqueadas", 19, "#B4BDCC"));
                var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var circle = ProgressRing(140, 14, fraction, (int)Math.Round(fraction * 100) + "%", 32);
                ((FrameworkElement)circle).Margin = new Thickness(0, 0, 26, 0);
                row.Children.Add(circle);
                row.Children.Add(detail);
                return row;
            }
            var big = new StackPanel { Orientation = Orientation.Horizontal };
            big.Children.Add(Tx(k.Unlocked.ToString("N0"), 64, "#FFFFFF", FontWeights.Bold, false));
            var of = Tx($" / {k.Total:N0}", 26, "#8D98AA", null, false);
            of.VerticalAlignment = VerticalAlignment.Bottom; of.Margin = new Thickness(0, 0, 0, 10);
            big.Children.Add(of);
            detail.Children.Add(big);
            detail.Children.Add(new ProgressBar { Style = (Style)FindResource("SlimBar"), Maximum = 1, Value = fraction, Margin = new Thickness(0, 6, 0, 12) });
            detail.Children.Add(Tx($"{(int)Math.Round(fraction * 100)}% " + XenonLauncher.Core.AppTexts.T("concluído"), 19, "#B4BDCC", null, false));
            return detail;
        }
        var note = Tx(card is null ? "" : card.Game.Source is "Steam" or "Epic" ? "Conquistas ainda não lidas para este jogo." : "Este jogo não tem conquistas no launcher.", 20, "#8D98AA");
        note.TextWrapping = TextWrapping.Wrap; note.VerticalAlignment = VerticalAlignment.Center;
        return note;
    }

    /// <summary>The latest posts of Steam about the game in focus (found by name when it is from another store). Fetched when the game in focus changes.</summary>
    private void LoadNews(bool force)
    {
        if (_conNewsBody is null) return;
        var card = _hero;
        var key = card?.Key ?? "";
        if (!force && key == _newsKey) return;
        _newsKey = key;
        if (card is null || _conNewsBody is null) { Fill(_conNewsBody, Tx("", 18)); return; }
        Fill(_conNewsBody, Tx("Carregando…", 20, "#8D98AA"));
        _ = ShowNewsAsync(card, key);
    }

    private async Task ShowNewsAsync(GameCard card, string key)
    {
        IReadOnlyList<XenonLauncher.Core.SteamNewsItem> items;
        try { items = await XenonLauncher.Core.SteamNews.FindAsync(LibraryService.Web, card.Game); }
        catch (Exception) { items = Array.Empty<XenonLauncher.Core.SteamNewsItem>(); }
        if (key != _newsKey || _conNewsBody is null) return; // the focus moved to another game meanwhile
        if (items.Count == 0)
        {
            var none = Tx("Sem atualizações encontradas para este jogo.", 20, "#8D98AA");
            none.TextWrapping = TextWrapping.Wrap; none.VerticalAlignment = VerticalAlignment.Center;
            Fill(_conNewsBody, none);
            return;
        }
        var list = new StackPanel();
        foreach (var item in items.Take(4))
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var title = Tx(item.Title, 20, "#FFFFFF", FontWeights.Medium, false);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            var date = Tx(item.Date == DateTime.MinValue ? "" : item.Date.ToString("d", CultureInfo.CurrentCulture), 17, "#8D98AA", null, false);
            date.Margin = new Thickness(18, 0, 0, 0); date.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(date, 1);
            row.Children.Add(title); row.Children.Add(date);
            list.Children.Add(row);
        }
        Fill(_conNewsBody, list);
    }

    // ---- Hub ---------------------------------------------------------------------------------------------------------

    private void EnsureHub()
    {
        if (_hubBuilt) return;
        _hubBuilt = true;

        // The big card of the game: art on the right fading into the dark on the left, name and details at the bottom.
        // HubHost has three columns (game card, gap, cards) and three rows (cards, gap, cards): everything stretches with the screen.
        HubHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.9, GridUnitType.Star) });
        HubHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        HubHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 380 });
        HubHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 200 });
        HubHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
        HubHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 200 });
        var card = new Grid { Background = Hex("#0E121B") };
        Grid.SetRow(card, 0); Grid.SetRowSpan(card, 3); Grid.SetColumn(card, 0);
        Round.SetRadius(card, 34);
        _hubArt = new Image { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Right };
        RenderOptions.SetBitmapScalingMode(_hubArt, BitmapScalingMode.Linear);
        card.Children.Add(_hubArt);
        card.Children.Add(new Rectangle { Fill = Grad(new Point(0, 0), new Point(1, 0), (0, "#F20E121B"), (0.45, "#990E121B"), (0.85, "#000E121B")) });
        card.Children.Add(new Rectangle { Fill = Grad(new Point(0, 1), new Point(0, 0), (0, "#E60E121B"), (0.5, "#000E121B")) });
        var info = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(56, 0, 56, 48), MaxWidth = 760 };
        var kicker = Tx("Continuar jogando", 20, "#FFFFFF", FontWeights.Bold);
        kicker.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        info.Children.Add(kicker);
        _hubLogo = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, Height = 120, MaxWidth = 460, Margin = new Thickness(0, 10, 0, 6), Visibility = Visibility.Collapsed };
        RenderOptions.SetBitmapScalingMode(_hubLogo, BitmapScalingMode.HighQuality);
        info.Children.Add(_hubLogo);
        _hubTitle = Tx("", 64, "#FFFFFF", FontWeights.Bold, false);
        _hubTitle.TextWrapping = TextWrapping.Wrap; _hubTitle.MaxHeight = 150; _hubTitle.TextTrimming = TextTrimming.CharacterEllipsis; _hubTitle.Margin = new Thickness(0, 6, 0, 0);
        info.Children.Add(_hubTitle);
        _hubMeta = Tx("", 22, "#C9D3E0", null, false);
        _hubMeta.TextTrimming = TextTrimming.CharacterEllipsis; _hubMeta.Margin = new Thickness(0, 10, 0, 0);
        info.Children.Add(_hubMeta);
        var play = new Border { CornerRadius = new CornerRadius(26), Padding = new Thickness(24, 9, 24, 9), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 22, 0, 0), Child = Tx("Start para jogar", 21, "#0A0E16", FontWeights.Bold) };
        play.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
        info.Children.Add(play);
        card.Children.Add(info);
        HubHost.Children.Add(card);

        // The cards on the right.
        var ach = HomeCard("Conquistas", out _hubAchBody);
        Grid.SetRow(ach, 0); Grid.SetColumn(ach, 2);
        HubHost.Children.Add(ach);
        var week = HomeCard("Últimos 7 dias", out _hubWeekBody);
        Grid.SetRow(week, 2); Grid.SetColumn(week, 2);
        HubHost.Children.Add(week);
    }

    // ---- Console -----------------------------------------------------------------------------------------------------

    private void EnsureConsole()
    {
        if (_consoleBuilt) return;
        _consoleBuilt = true;

        // Name and details of the game in focus, below the shelf.
        var caption = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(84, 446, 0, 0), MaxWidth = 1400 };
        _conLogo = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, Height = 110, MaxWidth = 520, Margin = new Thickness(0, 0, 0, 6), Visibility = Visibility.Collapsed };
        RenderOptions.SetBitmapScalingMode(_conLogo, BitmapScalingMode.HighQuality);
        _conTitle = Tx("", 42, "#FFFFFF", FontWeights.SemiBold, false);
        _conTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        _conMeta = Tx("", 22, "#C4CCD9", null, false);
        _conMeta.TextTrimming = TextTrimming.CharacterEllipsis; _conMeta.Margin = new Thickness(0, 4, 0, 0);
        caption.Children.Add(_conLogo);
        caption.Children.Add(_conTitle);
        caption.Children.Add(_conMeta);
        ConsoleHost.Children.Add(caption);

        // Three cards at the bottom.
        var cards = new Grid { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Bottom, Height = 270, Margin = new Thickness(84, 0, 84, 62) };
        cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.05, GridUnitType.Star) });
        cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
        var live = HomeCard("Jogos abertos", out _conLiveBody);
        var ach = HomeCard("Conquistas", out _conAchBody);
        var week = HomeCard("Últimas atualizações", out _conNewsBody);
        live.Margin = new Thickness(0, 0, 15, 0); ach.Margin = new Thickness(15, 0, 15, 0); week.Margin = new Thickness(15, 0, 0, 0);
        Grid.SetColumn(live, 0); Grid.SetColumn(ach, 1); Grid.SetColumn(week, 2);
        cards.Children.Add(live); cards.Children.Add(ach); cards.Children.Add(week);
        ConsoleHost.Children.Add(cards);
    }

    // ---- Data of the cards ---------------------------------------------------------------------------------------------

    private void QueueHomePanels()
    {
        if (!NewLook || _panelsQueued) return;
        _panelsQueued = true;
        Dispatcher.BeginInvoke(new Action(() => { _panelsQueued = false; RefreshHomePanels(); }), DispatcherPriority.Background);
    }

    private void RefreshHomePanels()
    {
        if (!NewLook) return;
        try
        {
            Fill(_hubAchBody, HeroAchBody(true));
            Fill(_hubWeekBody, WeekBody());
            Fill(_conLiveBody, LiveBody());
            Fill(_conAchBody, HeroAchBody());
            LoadNews(false);
        }
        catch (Exception ex) { XboxMode.Note("Painéis da Home: " + ex.Message); }

    }

    private (int Unlocked, int Total, int Completed, int Games)? AchTotals()
    {
        var known = SnapshotAch();
        var counted = AchievementGames().Where(c => known.TryGetValue(c.Key, out var k) && k.Total > 0).Select(c => known[c.Key]).ToList();
        if (counted.Count == 0) return null;
        return (counted.Sum(k => k.Unlocked), counted.Sum(k => k.Total), counted.Count(k => k.Unlocked >= k.Total), counted.Count);
    }

    /// <summary>Achievements of all the games read so far: a ring (Hub) or a number and a bar (Console).</summary>
    private UIElement AchBody(bool ring)
    {
        var t = AchTotals();
        if (t is not { } totals)
        {
            var note = Tx("Abra a página Conquistas para carregar o seu progresso.", 20, "#8D98AA");
            note.TextWrapping = TextWrapping.Wrap; note.VerticalAlignment = VerticalAlignment.Center;
            return note;
        }
        var fraction = totals.Total == 0 ? 0 : (double)totals.Unlocked / totals.Total;
        var percent = (int)Math.Round(fraction * 100);
        var detail = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        if (ring)
        {
            detail.Children.Add(Tx($"{totals.Unlocked:N0} / {totals.Total:N0}", 34, "#FFFFFF", FontWeights.Bold, false));
            detail.Children.Add(Tx(totals.Unlocked == 1 ? "conquista desbloqueada" : "conquistas desbloqueadas", 19, "#B4BDCC"));
            var line = Tx($"{totals.Completed} " + XenonLauncher.Core.AppTexts.T(totals.Completed == 1 ? "jogo 100% completo" : "jogos 100% completos"), 19, "#8D98AA", null, false);
            line.Margin = new Thickness(0, 8, 0, 0);
            detail.Children.Add(line);
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var circle = ProgressRing(140, 14, fraction, percent + "%", 32);
            ((FrameworkElement)circle).Margin = new Thickness(0, 0, 26, 0);
            row.Children.Add(circle);
            row.Children.Add(detail);
            return row;
        }
        var big = new StackPanel { Orientation = Orientation.Horizontal };
        big.Children.Add(Tx(totals.Unlocked.ToString("N0"), 64, "#FFFFFF", FontWeights.Bold, false));
        var of = Tx($" / {totals.Total:N0}", 26, "#8D98AA", null, false);
        of.VerticalAlignment = VerticalAlignment.Bottom; of.Margin = new Thickness(0, 0, 0, 10);
        big.Children.Add(of);
        detail.Children.Add(big);
        var bar = new ProgressBar { Style = (Style)FindResource("SlimBar"), Maximum = 1, Value = fraction, Margin = new Thickness(0, 6, 0, 12) };
        detail.Children.Add(bar);
        var sub = Tx($"{percent}% " + XenonLauncher.Core.AppTexts.T("concluído no total") + $" · {totals.Completed} " + XenonLauncher.Core.AppTexts.T(totals.Completed == 1 ? "jogo 100% completo" : "jogos 100% completos"), 19, "#B4BDCC", null, false);
        sub.TextWrapping = TextWrapping.Wrap;
        detail.Children.Add(sub);
        return detail;
    }

    /// <summary>Minutes played in each of the last 7 days (today highlighted).</summary>
    private UIElement WeekBody()
    {
        var days = PlayLog.Stats(_all).Days;
        var total = days.Sum(d => d.Minutes);
        var root = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(Tx(total == 0 ? "0 min" : HoursText(total), 34, "#FFFFFF", FontWeights.Bold, false));
        var hint = Tx(total == 0 ? "ainda sem partidas" : "de jogo", 19, "#8D98AA");
        hint.VerticalAlignment = VerticalAlignment.Bottom; hint.Margin = new Thickness(12, 0, 0, 5);
        head.Children.Add(hint);
        root.Children.Add(head);

        var max = Math.Max(1, days.Count == 0 ? 1 : days.Max(d => d.Minutes));
        var bars = new Grid { Height = 92, Margin = new Thickness(0, 10, 0, 0) };
        for (var i = 0; i < days.Count; i++)
        {
            bars.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var column = new Grid();
            column.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            column.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var bar = new Border { Width = 28, Height = 6 + 56.0 * days[i].Minutes / max, CornerRadius = new CornerRadius(8), VerticalAlignment = VerticalAlignment.Bottom, Background = Hex("#3A4A68") };
            if (i == days.Count - 1) bar.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            var letter = Tx(DayLetter(days[i].Day), 15, i == days.Count - 1 ? "#FFFFFF" : "#8D98AA", null, false);
            letter.HorizontalAlignment = HorizontalAlignment.Center; letter.Margin = new Thickness(0, 6, 0, 0);
            Grid.SetRow(letter, 1);
            column.Children.Add(bar); column.Children.Add(letter);
            Grid.SetColumn(column, i);
            bars.Children.Add(column);
        }
        root.Children.Add(bars);
        return root;
    }

    /// <summary>The games that are open or paused (Quick Resume), up to three.</summary>
    private UIElement LiveBody()
    {
        var live = LiveCards();
        var list = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        if (live.Count == 0)
        {
            list.Children.Add(Tx("Nenhum jogo aberto agora.", 22, "#B4BDCC"));
            var note = Tx("Os jogos abertos ficam aqui, prontos para continuar.", 18, "#6F7A8C");
            note.TextWrapping = TextWrapping.Wrap; note.Margin = new Thickness(0, 6, 0, 0);
            list.Children.Add(note);
            return list;
        }
        foreach (var card in live.Take(3))
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var dot = new Ellipse { Width = 14, Height = 14, Fill = Hex(card.IsPaused ? "#E0A82E" : "#2FE07B"), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
            var name = Tx(card.Name, 22, "#FFFFFF", FontWeights.SemiBold, false);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            var state = Tx(card.IsPaused ? card.PausedText : card.OpenText, 18, "#8D98AA", null, false);
            state.Margin = new Thickness(14, 0, 0, 0); state.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(name, 1); Grid.SetColumn(state, 2);
            row.Children.Add(dot); row.Children.Add(name); row.Children.Add(state);
            list.Children.Add(row);
        }
        return list;
    }
}
