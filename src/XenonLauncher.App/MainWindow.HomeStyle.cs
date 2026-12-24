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
//   Estante: tabs on top, the game in focus (logo, details, Start to play) with a card of facts, and a shelf of tall (600x900) covers where the one in focus grows.
//   Console: page tabs on top, a shelf of games where the one in focus grows, its name below and info cards at the bottom.
// All three share the same data (the hero, the Recentes row, the pages); this file only moves things and builds the extra panels.
public partial class MainWindow
{
    private static readonly string[] HomeLooks = { "Classic", "Shelf", "Console", "Carousel" };

    private static string HomeLookName(string look) => look switch { "Shelf" => "Estante", "Console" => "Console", "Carousel" => "Galeria", _ => "Clássico" };

    private string _appliedLook = "";
    private bool _shelfBuilt, _consoleBuilt, _panelsQueued;
    private DataTemplate? _classicTemplate, _shelfTemplate;
    private Brush? _dockBackground;
    private Thickness _dockBorder;
    private System.Windows.Media.Effects.Effect? _dockEffect;

    // Estante (Shelf)
    private Grid? _shelfHost, _shelfFacts;
    private Image? _shelfLogo;
    private StackPanel? _shelfInfo;
    private TextBlock? _shelfTitle, _shelfMeta, _shelfLabel;
    private DataTemplate? _portraitTemplate;
    // Console
    private TextBlock? _conTitle, _conMeta;
    private Image? _conLogo;
    private Grid? _conLiveBody, _conAchBody, _conNewsBody;
    private string _newsKey = "";
    // Galeria (Carousel)
    private bool _carouselBuilt;
    private Grid? _carouselHost, _carAchBody;
    private Image? _carLogo;
    private StackPanel? _carCaption;
    private TextBlock? _carTitle, _carMeta;
    private DataTemplate? _carouselTemplate;
    private Thickness _recentRowMargin;

    private bool NewLook => Cfg.HomeLook != "Classic";

    /// <summary>The games that are open or paused share the start of Recentes in the Estante, Console and Galeria looks (they have no strip of their own).</summary>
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
        var shelf = look == "Shelf";
        var console = look == "Console";
        var carousel = look == "Carousel";
        var tabs = console || carousel || shelf; // text tabs on top
        var classic = !shelf && !console && !carousel;

        if (first)
        {
            _classicTemplate = RecentRow.ItemTemplate;
            _recentRowMargin = RecentRow.Margin;
            _dockBackground = Dock.Background; _dockBorder = Dock.BorderThickness; _dockEffect = Dock.Effect;
        }

        // The art and the shades behind the Home.
        ClassicShade.Visibility = classic ? Visibility.Visible : Visibility.Collapsed;
        HeroInfo.Visibility = classic ? Visibility.Visible : Visibility.Collapsed;
        StyleShade.Visibility = tabs ? Visibility.Visible : Visibility.Collapsed;
        if (shelf)
            StyleShade.Fill = Grad(new Point(0, 0), new Point(0, 1), (0, "#8C05080E"), (0.28, "#2E05080E"), (0.5, "#4A05080E"), (0.74, "#EB05080E"), (1, "#FF05080E"));
        else if (carousel)
            StyleShade.Fill = Grad(new Point(0, 0), new Point(0, 1), (0, "#D005080E"), (0.35, "#A805080E"), (0.7, "#E605080E"), (1, "#FF05080E"));
        else if (console)
            StyleShade.Fill = Grad(new Point(0, 0), new Point(0, 1), (0, "#B805080E"), (0.3, "#2605080E"), (0.52, "#1A05080E"), (0.74, "#DB05080E"), (1, "#FF05080E"));
        BottomFade.Visibility = classic ? Visibility.Visible : Visibility.Collapsed;
        if (shelf) EnsureShelf();
        if (console) EnsureConsole();
        if (carousel) EnsureCarousel();
        if (_carouselHost is not null) _carouselHost.Visibility = carousel ? Visibility.Visible : Visibility.Collapsed;
        if (_shelfHost is not null) _shelfHost.Visibility = shelf ? Visibility.Visible : Visibility.Collapsed;
        _newsKey = ""; // the news card of the new look loads again
        ConsoleHost.Visibility = console ? Visibility.Visible : Visibility.Collapsed;

        StyleNav(look);

        // The other pages no longer need room for the dock when the tabs are on top.
        var pages = tabs ? new Thickness(80, 0, 80, 96) : new Thickness(80, 0, 80, 176);
        LibraryPage.Margin = StorePage.Margin = FriendsPage.Margin = AchPage.Margin = pages;

        // Row of recent games: its template, size and place depend on the look.
        if (shelf)
        {
            RecentRow.Margin = _recentRowMargin;
            _portraitTemplate ??= MakeCarouselTemplate("PortraitTile");
            RecentRow.ItemTemplate = _portraitTemplate;
            RecentStack.VerticalAlignment = VerticalAlignment.Top;
            RecentLabel.Visibility = Visibility.Collapsed; // the label, sizes and position: FitShelf
        }
        else if (carousel)
        {
            _carouselTemplate ??= MakeCarouselTemplate();
            RecentRow.ItemTemplate = _carouselTemplate;
            RecentStack.VerticalAlignment = VerticalAlignment.Top;
            RecentLabel.Visibility = Visibility.Collapsed; // sizes and position: FitCarousel (after the height of the screen)
        }
        else if (console)
        {
            RecentRow.Margin = _recentRowMargin;
            _shelfTemplate ??= MakeShelfTemplate();
            RecentRow.ItemTemplate = _shelfTemplate;
            RecentStack.VerticalAlignment = VerticalAlignment.Top;
            RecentStack.Margin = new Thickness(-12, 150, 0, 0);
            RecentLabel.Visibility = Visibility.Collapsed;
            RecentScroll.Height = 270;
        }
        else
        {
            RecentRow.Margin = _recentRowMargin;
            if (_classicTemplate is not null) RecentRow.ItemTemplate = _classicTemplate;
            RecentStack.VerticalAlignment = VerticalAlignment.Bottom;
            RecentStack.Margin = new Thickness(0, 0, 0, 196);
            RecentLabel.Visibility = Visibility.Visible;
            RecentScroll.ClearValue(HeightProperty);
            RecentRow.Resources["TileSize"] = 220d;
        }

        if (first) HomePage.SizeChanged += (_, _) => { FitShelf(); FitCarousel(); };
        FitShelf();
        FitCarousel();
        _shelfSig = "\u0000";
        RefreshOpenShelf();
        _homeSig = "";
        if (_all.Count > 0) Rebuild();
        SyncHeroLayers();
        RefreshHomePanels();
        Dispatcher.BeginInvoke(new Action(() => { if (_page == "Home" && _detail is null && SettingsPage.Visibility != Visibility.Visible) FocusContent(); }), DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Estante: everything follows the height of the screen (in layout units, so any resolution and "Escala da interface" looks the same): the tall covers,
    /// the label above them and the block of the game in focus. The cover in focus grows by 1.27 over its neighbours (it needs the room above and below).
    /// </summary>
    private void FitShelf()
    {
        if (Cfg.HomeLook != "Shelf") return;
        double width = HomePage.ActualWidth, height = HomePage.ActualHeight;
        if (width < 400 || height < 300) return;
        var tileH = Math.Clamp(Math.Round(height * 0.33), 200, 520);
        var tileW = Math.Round(tileH * 2 / 3);        // 600x900
        var grow = Math.Round(tileH * 0.135);         // what the cover in focus gains on each side (scale 1.27)
        RecentRow.Resources["CarTileW"] = tileW;
        RecentRow.Resources["CarTileH"] = tileH;
        var tileTop = Math.Round(height * 0.585);
        // The scroll cuts what is outside of it: the first cover, grown (and with its ring and glow), needs room to its left, so the row starts further in
        // and the stack is moved back by the same amount (the first cover stays at the left margin of the screen, like the texts).
        const double room = 64;
        RecentStack.Margin = new Thickness(6 - room, tileTop - grow - 12, 0, 0);
        RecentScroll.Height = tileH + 2 * grow + 24;
        RecentRow.Margin = new Thickness(_recentRowMargin.Left + room + 40, grow + 12, _recentRowMargin.Right + 90, 0); // room at both ends: the first and the last cover grow without touching the edges of the screen
        if (_shelfLabel is not null) _shelfLabel.Margin = new Thickness(84, Math.Round(height * 0.465), 0, 0);
        if (_shelfInfo is not null) _shelfInfo.Margin = new Thickness(84, Math.Round(height * 0.115), 0, 0);
        if (_shelfFacts?.Parent is FrameworkElement card) card.Margin = new Thickness(0, Math.Round(height * 0.115), 84, 0);
        if (_shelfLogo is not null) _shelfLogo.Height = Math.Clamp(Math.Round(height * 0.10), 70, 150);
    }

    /// <summary>Galeria: padding at both ends of the row so even the first and the last game can sit in the middle of the screen.</summary>
    private void FitCarousel()
    {
        if (Cfg.HomeLook != "Carousel") return;
        double width = HomePage.ActualWidth, height = HomePage.ActualHeight;
        if (width < 400 || height < 300) return;
        // Everything follows the height of the screen (in layout units, so any resolution and "Escala da interface" looks the same).
        var tileH = Math.Clamp(Math.Round(height * 0.40), 240, 640);
        var tileW = Math.Round(tileH * 2 / 3);        // 600x900
        var stageW = Math.Round(tileH * 1.6);         // the wallpaper that opens over the cover
        var overflow = (stageW - tileW) / 2;
        RecentRow.Resources["CarTileW"] = tileW;
        RecentRow.Resources["CarTileH"] = tileH;
        RecentRow.Resources["CarStageW"] = stageW;
        RecentRow.Resources["CarStageH"] = tileH + 8;
        RecentRow.Resources["CarStageMargin"] = new Thickness(-overflow, -4, -overflow, -4);
        // The cover in focus takes room around itself for its wallpaper, so the covers next to it stay clear of it (a gap of 30 units).
        const double gap = 30;
        RecentRow.Resources["CarFocusMargin"] = new Thickness(overflow + gap - 34, 0, overflow + gap, 0);
        // The whole (covers, then logo, details and achievements) sits in the middle of the room under the tabs.
        var content = tileH + 14 + 44 + 270;
        var top = Math.Max(Math.Round(height * 0.12), Math.Round((height + 80 - content) / 2));
        RecentStack.Margin = new Thickness(-56, top, 0, 0); // the scroll has a left margin of 56 of its own
        RecentScroll.Height = tileH + 40;
        var pad = Math.Max(40, width / 2 - tileW / 2 - 56 - 28);
        RecentRow.Margin = new Thickness(pad, 14, pad, 0);
        if (_carCaption is not null) _carCaption.Margin = new Thickness(0, top + 14 + tileH + 44, 0, 0);
        if (_carLogo is not null) _carLogo.Height = Math.Clamp(Math.Round(height * 0.085), 70, 150);
    }

    /// <summary>Galeria: the covers other than the one in focus are turned towards the middle (left ones one way, right ones the other).</summary>
    private void UpdateCarouselTilt(GameCard? focused)
    {
        if (Cfg.HomeLook != "Carousel") return;
        var focusIndex = focused is null ? -1 : RecentRow.Items.IndexOf(focused);
        for (var i = 0; i < RecentRow.Items.Count; i++)
        {
            if (RecentRow.ItemContainerGenerator.ContainerFromIndex(i) is not DependencyObject box || FindTilted(box) is not { } cover) continue;
            var target = focusIndex < 0 ? 0 : Math.Sign(i - focusIndex); // left of the focus: -1, right: +1
            if (Math.Abs(cover.Tilt - target) < 0.001) continue;
            cover.BeginAnimation(TiltedCover.TiltProperty, new System.Windows.Media.Animation.DoubleAnimation(target, TimeSpan.FromMilliseconds(220))
            { EasingFunction = new System.Windows.Media.Animation.QuadraticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } });
        }
    }

    private static TiltedCover? FindTilted(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is TiltedCover cover) return cover;
            if (FindTilted(child) is { } found) return found;
        }
        return null;
    }

    /// <summary>The pages of the dock: text tabs at the top (Estante, Console, Galeria) or the floating dock (Classic).</summary>
    private void StyleNav(string look)
    {
        var console = look is "Console" or "Carousel" or "Shelf"; // they use the text tabs
        DockItems.Orientation = Orientation.Horizontal;
        if (console)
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
                    label.Style = (Style)FindResource(console ? "DockLabelTab" : "DockLabel");
            }
        }
    }

    /// <summary>The Console tile (square, the one in focus grows) with the same events as the Classic tile of the row.</summary>
    private DataTemplate MakeCarouselTemplate(string style = "CarouselTile")
    {
        var tile = new FrameworkElementFactory(typeof(Button));
        tile.SetValue(StyleProperty, (Style)FindResource(style));
        tile.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler(OnRowClick));
        tile.AddHandler(FrameworkElement.LoadedEvent, new RoutedEventHandler(OnCardLoaded));
        tile.AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnItemFocus));
        // the wallpaper that opens over the neighbours must be above them
        tile.AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((s, _) => Raise(s, 10)));
        tile.AddHandler(Keyboard.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((s, _) => Raise(s, 0)));
        return new DataTemplate { VisualTree = tile };

        static void Raise(object sender, int z)
        {
            if (sender is DependencyObject d && VisualTreeHelper.GetParent(d) is UIElement container) Panel.SetZIndex(container, z);
        }
    }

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
        var showName = HeroLogo.Source is null && _hero?.LogoPending != true; // the name waits while the logo of the game is being read
        var hasLogo = HeroLogo.Source is not null; // the logo of the game replaces its name, like in the Classic Home
        if (_shelfLogo is not null) { _shelfLogo.Source = HeroLogo.Source; _shelfLogo.Visibility = hasLogo ? Visibility.Visible : Visibility.Collapsed; }
        if (_shelfTitle is not null) { _shelfTitle.Text = _hero?.Name ?? ""; _shelfTitle.Visibility = showName ? Visibility.Visible : Visibility.Collapsed; }
        if (_shelfMeta is not null) _shelfMeta.Text = HeroMeta.Text;
        if (_shelfFacts is not null && Cfg.HomeLook == "Shelf") FillShelfFacts();
        if (_conLogo is not null) { _conLogo.Source = HeroLogo.Source; _conLogo.Visibility = hasLogo ? Visibility.Visible : Visibility.Collapsed; }
        if (_conTitle is not null) { _conTitle.Text = _hero?.Name ?? ""; _conTitle.Visibility = showName ? Visibility.Visible : Visibility.Collapsed; }
        if (_conMeta is not null) _conMeta.Text = HeroMeta.Text;
        if (_carLogo is not null) { _carLogo.Source = HeroLogo.Source; _carLogo.Visibility = hasLogo ? Visibility.Visible : Visibility.Collapsed; }
        if (_carTitle is not null) { _carTitle.Text = _hero?.Name ?? ""; _carTitle.Visibility = showName ? Visibility.Visible : Visibility.Collapsed; }
        if (_carMeta is not null) _carMeta.Text = HeroMeta.Text;
        if (_carAchBody is not null && Cfg.HomeLook == "Carousel") Fill(_carAchBody, HeroAchBody());
        if (_conAchBody is not null && Cfg.HomeLook == "Console") { Fill(_conAchBody, HeroAchBody()); LoadNews(false); }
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
        var note = Tx(card is null ? "" : card.Game.Source is "Steam" or "Epic" || RaOn(card.Game) ? "Conquistas ainda não lidas para este jogo." : "Este jogo não tem conquistas no launcher.", 20, "#8D98AA");
        note.TextWrapping = TextWrapping.Wrap; note.VerticalAlignment = VerticalAlignment.Center;
        return note;
    }

    private Grid? NewsBody => Cfg.HomeLook == "Console" ? _conNewsBody : null;

    /// <summary>The latest posts of Steam about the game in focus (found by name when it is from another store). Fetched when the game in focus changes.</summary>
    private void LoadNews(bool force)
    {
        if (NewsBody is null) return;
        var card = _hero;
        var key = card?.Key ?? "";
        if (!force && key == _newsKey) return;
        _newsKey = key;
        if (card is null) { Fill(NewsBody, Tx("", 18)); return; }
        Fill(NewsBody, Tx("Carregando…", 20, "#8D98AA"));
        _ = ShowNewsAsync(card, key);
    }

    private async Task ShowNewsAsync(GameCard card, string key)
    {
        IReadOnlyList<XenonLauncher.Core.SteamNewsItem> items;
        try { items = await XenonLauncher.Core.SteamNews.FindAsync(LibraryService.Web, card.Game); }
        catch (Exception) { items = Array.Empty<XenonLauncher.Core.SteamNewsItem>(); }
        if (key != _newsKey || NewsBody is null) return; // the focus moved to another game meanwhile
        if (items.Count == 0)
        {
            var none = Tx("Sem atualizações encontradas para este jogo.", 20, "#8D98AA");
            none.TextWrapping = TextWrapping.Wrap; none.VerticalAlignment = VerticalAlignment.Center;
            Fill(NewsBody, none);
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
        Fill(NewsBody, list);
    }

    // ---- Estante ---------------------------------------------------------------------------------------------------------

    private void EnsureShelf()
    {
        if (_shelfBuilt) return;
        _shelfBuilt = true;
        _shelfHost = new Grid { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        var parent = (Panel)ConsoleHost.Parent;
        parent.Children.Insert(parent.Children.IndexOf(ConsoleHost) + 1, _shelfHost);

        // A shade on the left so the text reads over any wallpaper.
        _shelfHost.Children.Add(new Rectangle { Fill = Grad(new Point(0, 0), new Point(1, 0), (0, "#EB05080E"), (0.4, "#8C05080E"), (0.72, "#0005080E")) });

        // The game in focus: logo (or name), details and the hint to play.
        _shelfInfo = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(84, 120, 0, 0), MaxWidth = 980 };
        _shelfLogo = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, Height = 100, MaxWidth = 560, Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
        RenderOptions.SetBitmapScalingMode(_shelfLogo, BitmapScalingMode.HighQuality);
        _shelfTitle = Tx("", 64, "#FFFFFF", FontWeights.Bold, false);
        _shelfTitle.TextWrapping = TextWrapping.Wrap; _shelfTitle.MaxHeight = 150; _shelfTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        _shelfMeta = Tx("", 23, "#CDD5E2", null, false);
        _shelfMeta.TextTrimming = TextTrimming.CharacterEllipsis; _shelfMeta.Margin = new Thickness(0, 12, 0, 0);
        var play = new Border { CornerRadius = new CornerRadius(26), Padding = new Thickness(26, 10, 26, 10), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 22, 0, 0), Background = Brushes.White, Child = Tx("Start para jogar", 21, "#0A0E16", FontWeights.Bold) };
        _shelfInfo.Children.Add(_shelfLogo);
        _shelfInfo.Children.Add(_shelfTitle);
        _shelfInfo.Children.Add(_shelfMeta);
        _shelfInfo.Children.Add(play);
        _shelfHost.Children.Add(_shelfInfo);

        // The card of facts (top right): achievements of the game in focus, time played, disk space.
        _shelfFacts = new Grid { Margin = new Thickness(30, 26, 30, 24) };
        var card = new Border { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Width = 520, Margin = new Thickness(0, 120, 84, 0), CornerRadius = new CornerRadius(28), Background = Hex("#B80E131E"), BorderBrush = Hex("#14FFFFFF"), BorderThickness = new Thickness(1), Child = _shelfFacts };
        _shelfHost.Children.Add(card);

        // Label of the shelf.
        _shelfLabel = Tx("Continue de onde parou", 23, "#E8EDF6", FontWeights.Bold);
        _shelfLabel.HorizontalAlignment = HorizontalAlignment.Left; _shelfLabel.VerticalAlignment = VerticalAlignment.Top;
        _shelfHost.Children.Add(_shelfLabel);
    }

    /// <summary>The card of facts of the game in focus.</summary>
    private void FillShelfFacts()
    {
        if (_shelfFacts is null) return;
        var card = _hero;
        var list = new StackPanel();
        list.Children.Add(HeroAchBody(true));
        if (card is not null)
        {
            var minutes = App.Settings.PlayRecords.TryGetValue(card.Key, out var rec) ? rec.Minutes : 0;
            void Fact(string label, string? value)
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                var row = new Grid { Margin = new Thickness(0, 10, 0, 0) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var name = Tx(label, 19, "#9AA6B8");
                var val = Tx(value, 22, "#FFFFFF", FontWeights.SemiBold, false);
                Grid.SetColumn(val, 1);
                row.Children.Add(name); row.Children.Add(val);
                list.Children.Add(row);
            }
            Fact("Última vez jogado", card.LastPlayedText);
            if (minutes > 0) Fact("Tempo de jogo", HoursText(minutes));
            if (card.Game.SizeOnDisk > 0) Fact("Espaço no disco", Size(card.Game.SizeOnDisk));
        }
        Fill(_shelfFacts, list);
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

    // ---- Galeria (Carousel) --------------------------------------------------------------------------------------------

    private void EnsureCarousel()
    {
        if (_carouselBuilt) return;
        _carouselBuilt = true;
        _carouselHost = new Grid { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        var parent = (Panel)ConsoleHost.Parent;
        parent.Children.Insert(parent.Children.IndexOf(ConsoleHost) + 1, _carouselHost);

        // Logo (or name), details and achievements of the game in focus, centred under the carousel.
        var caption = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 520, 0, 0), MaxWidth = 1100 };
        _carLogo = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, Height = 120, MaxWidth = 560, Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
        RenderOptions.SetBitmapScalingMode(_carLogo, BitmapScalingMode.HighQuality);
        _carTitle = Tx("", 46, "#FFFFFF", FontWeights.SemiBold, false);
        _carTitle.TextTrimming = TextTrimming.CharacterEllipsis; _carTitle.HorizontalAlignment = HorizontalAlignment.Center;
        _carMeta = Tx("", 22, "#C4CCD9", null, false);
        _carMeta.TextTrimming = TextTrimming.CharacterEllipsis; _carMeta.HorizontalAlignment = HorizontalAlignment.Center; _carMeta.Margin = new Thickness(0, 6, 0, 0);
        _carAchBody = new Grid { Width = 420, Margin = new Thickness(0, 26, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        _carCaption = caption;
        caption.Children.Add(_carLogo);
        caption.Children.Add(_carTitle);
        caption.Children.Add(_carMeta);
        caption.Children.Add(_carAchBody);
        _carouselHost.Children.Add(caption);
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
            if (Cfg.HomeLook == "Shelf") FillShelfFacts();
            Fill(_carAchBody, HeroAchBody());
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

    /// <summary>Achievements of all the games read so far: a ring or a number and a bar.</summary>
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
