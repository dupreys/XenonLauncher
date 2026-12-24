using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using XenonLauncher.Core;
using XenonLauncher.Core.GameAchievements;

namespace XenonLauncher.App;

/// <summary>
/// The menu over a running game (Select + Start held), laid out like a console's pause screen: a borderless, always-on-top window with the
/// game's art dimmed behind it, the game's name and session on the left over a big Continue button and a grid of actions, and the game's
/// achievements (the latest ones first) on the right. The launcher itself stays where it was; the controller is read by the launcher's
/// poller, which passes the buttons here.
/// </summary>
internal sealed class InGameMenu : Window
{
    internal sealed record Item(string Id, string Text, string Glyph, bool Confirm = false, bool Keep = false, List<Item>? Children = null); // Keep: the menu stays open after it

    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);
    private static SolidColorBrush Rgb(byte a, byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromArgb(a, r, g, b)); x.Freeze(); return x; }
    private static readonly Brush Gold = Rgb(255, 0xFF, 0xC8, 0x57), Green = Rgb(255, 0x6B, 0xE0, 0x9A);

    private readonly List<(Item Item, Border Box, TextBlock Label, TextBlock Glyph)> _rows = new();
    private readonly Action<string> _choose;
    private readonly StackPanel _ach = new();
    private readonly Dictionary<string, string> _texts = new();
    private readonly StackPanel _host = new();
    private List<Item> _top = new();
    private Item? _open; // the entry whose submenu is on screen
    private int _cols = 2;
    private TextBlock? _hintB;
    private int _index;
    private string? _armed;

    public IntPtr Handle => new WindowInteropHelper(this).Handle;

    public void KeepOnTop() => WindowFront.KeepOnTop(Handle);

    public InGameMenu(GameCard card, bool isApp, DateTime started, IEnumerable<Item> items, double scale, Action<string> choose)
    {
        _choose = choose;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false; // the game keeps the focus (and, in the Xbox shell, stays the app being shown)
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = 0; Top = 0;
        Width = SystemParameters.PrimaryScreenWidth;
        Height = SystemParameters.PrimaryScreenHeight;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        Foreground = Brushes.White;

        var root = new Grid();

        // An opaque dark base: the frozen picture of the game never shows behind the menu (a console shows the game's art there, not the last frame).
        root.Children.Add(new System.Windows.Shapes.Rectangle { Fill = Rgb(0xFF, 0x05, 0x07, 0x0B), IsHitTestVisible = false });
        // the game's wallpaper, faded: it loads a moment later when it was not in memory (the card tells when it arrives)
        if (!isApp)
        {
            var wallpaper = new Image { Stretch = Stretch.UniformToFill, Opacity = 0.62, IsHitTestVisible = false };
            void SetArt() => wallpaper.Source = card.HeroArt ?? card.Wide ?? card.Cover;
            SetArt();
            card.EnsureWideLoaded();
            System.ComponentModel.PropertyChangedEventHandler changed = (_, _) => Dispatcher.BeginInvoke(new Action(SetArt));
            card.PropertyChanged += changed;
            Closed += (_, _) => card.PropertyChanged -= changed;
            root.Children.Add(wallpaper);
        }
        root.Children.Add(new System.Windows.Shapes.Rectangle
        {
            IsHitTestVisible = false,
            Fill = new LinearGradientBrush(new GradientStopCollection
            {
                new GradientStop(Color.FromArgb(0xF2, 0x05, 0x07, 0x0B), 0),
                new GradientStop(Color.FromArgb(0xD8, 0x07, 0x0A, 0x10), 0.42),
                new GradientStop(Color.FromArgb(0x90, 0x07, 0x0A, 0x10), 1),
            }, new Point(0, 0), new Point(1, 0)),
        });
        root.Children.Add(new System.Windows.Shapes.Rectangle
        {
            IsHitTestVisible = false,
            Fill = new LinearGradientBrush(new GradientStopCollection
            {
                new GradientStop(Color.FromArgb(0xB0, 0, 0, 0), 0),
                new GradientStop(Color.FromArgb(0x00, 0, 0, 0), 0.2),
                new GradientStop(Color.FromArgb(0x00, 0, 0, 0), 0.8),
                new GradientStop(Color.FromArgb(0xC0, 0, 0, 0), 1),
            }, new Point(0, 0), new Point(0, 1)),
        });

        // everything is laid out for 1920 x 1080 and scaled to the screen and the interface scale
        var stage = new Grid { Width = 1920, Height = 1080, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        stage.RowDefinitions.Add(new RowDefinition { Height = new GridLength(110) });
        stage.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        stage.RowDefinitions.Add(new RowDefinition { Height = new GridLength(96) });

        // ---- top bar: paused badge, wordmark, clock -------------------------------------------------------------
        var top = new Grid { Margin = new Thickness(90, 0, 90, 0) };
        var badge = new Border { Background = Rgb(0xC0, 0x10, 0x14, 0x1C), BorderBrush = Rgb(0x40, 255, 255, 255), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20), Padding = new Thickness(18, 8, 20, 8), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        var badgeRow = new StackPanel { Orientation = Orientation.Horizontal };
        badgeRow.Children.Add(Icon("\uE769", 20, Gold, new Thickness(0, 0, 10, 0)));
        badgeRow.Children.Add(new TextBlock { Text = AppTexts.T(isApp ? "Aplicativo aberto" : "Jogo pausado"), FontSize = 20, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        badge.Child = badgeRow;
        top.Children.Add(badge);
        top.Children.Add(new TextBlock { Text = "XENON", FontSize = 22, FontWeight = FontWeights.Bold, Foreground = Res("Ring"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        top.Children.Add(new TextBlock { Text = DateTime.Now.ToString("HH:mm"), FontSize = 26, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetRow(top, 0);
        stage.Children.Add(top);

        // ---- body ---------------------------------------------------------------------------------------------------------
        var body = new Grid { Margin = new Thickness(90, 0, 90, 0) };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(720) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(640) });

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        if (!isApp && card.BadgeText.Length > 0)
            left.Children.Add(new Border { Background = Rgb(0xD0, 0x10, 0x14, 0x1C), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 4, 12, 4), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 16), Child = new TextBlock { Text = card.SourceLabel, FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = Res("TextSoft") } });
        if (!isApp && card.Logo is { } logo)
            left.Children.Add(new Image { Source = logo, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, MaxHeight = 150, MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12) });
        else
            left.Children.Add(new TextBlock { Text = card.Name, FontSize = 58, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, MaxHeight = 150, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 10) });
        var session = DateTime.UtcNow - started;
        var sessionText = session.TotalMinutes < 1 ? AppTexts.T("começou agora") : session.TotalHours >= 1 ? $"{(int)session.TotalHours} h {session.Minutes:00} min" : $"{(int)session.TotalMinutes} min";
        left.Children.Add(new TextBlock { Text = AppTexts.T("Nesta sessão") + " · " + sessionText, FontSize = 22, Foreground = Res("TextMuted"), Margin = new Thickness(0, 0, 0, 34) });

        _top = items.ToList();
        left.Children.Add(_host);
        Build(_top, null);
        Grid.SetColumn(left, 0);
        body.Children.Add(left);

        // ---- right: what the player has done in this game ---------------------------------------------------------
        if (!isApp)
        {
            var side = new Border
            {
                Background = Rgb(0xC8, 0x0C, 0x10, 0x18), BorderBrush = Rgb(0x30, 255, 255, 255), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(26),
                Padding = new Thickness(30, 26, 30, 26), VerticalAlignment = VerticalAlignment.Center, Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 0, Opacity = 0.5, Color = Colors.Black },
            };
            var panel = new StackPanel();
            // totals
            var minutes = App.Settings.PlayRecords.TryGetValue(card.Key, out var rec) ? rec.Minutes : 0;
            var stats = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 22) };
            stats.Children.Add(Stat(AppTexts.T("Tempo jogado"), minutes <= 0 ? "—" : minutes >= 60 ? $"{minutes / 60.0:0.#} h" : $"{minutes} min"));
            stats.Children.Add(Stat(AppTexts.T("Último jogo"), card.LastPlayedText is { Length: > 0 } last ? last : "—"));
            panel.Children.Add(stats);
            panel.Children.Add(new Border { Height = 1, Background = Rgb(0x30, 255, 255, 255), Margin = new Thickness(0, 0, 0, 20) });
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            head.Children.Add(Icon("\uE735", 24, Gold, new Thickness(0, 0, 12, 0)));
            head.Children.Add(new TextBlock { Text = AppTexts.T("Conquistas"), FontSize = 26, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
            panel.Children.Add(head);
            _ach.Children.Add(new TextBlock { Text = AppTexts.T("Carregando conquistas…"), FontSize = 18, Foreground = Res("TextMuted") });
            panel.Children.Add(_ach);
            side.Child = panel;
            Grid.SetColumn(side, 2);
            body.Children.Add(side);
        }
        Grid.SetRow(body, 1);
        stage.Children.Add(body);

        // ---- bottom bar: button hints --------------------------------------------------------------------------------
        var hints = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 90, 0) };
        hints.Children.Add(Hint("A", AppTexts.T("Selecionar"), Rgb(255, 0x3F, 0xB9, 0x50), out _));
        hints.Children.Add(Hint("B", AppTexts.T("Continuar o jogo"), Rgb(255, 0xE5, 0x4B, 0x4B), out _hintB));
        Grid.SetRow(hints, 2);
        stage.Children.Add(hints);

        root.Children.Add(new Viewbox { Stretch = Stretch.Uniform, Child = stage });
        Content = root;
        Paint();

        KeyDown += OnKey;
        SourceInitialized += (_, _) =>
        {
            const int ExStyle = -20;
            const int NoActivate = 0x08000000, ToolWindow = 0x00000080;
            var style = GetWindowLong(Handle, ExStyle);
            SetWindowLong(Handle, ExStyle, style | NoActivate | ToolWindow);
            HwndSource.FromHwnd(Handle)?.AddHook(Hook);
        };
    }

    private static TextBlock Icon(string glyph, double size, Brush brush, Thickness margin) => new()
    {
        Text = glyph, FontFamily = (FontFamily)Application.Current.FindResource("IconFont"), FontSize = size, Foreground = brush, Margin = margin, VerticalAlignment = VerticalAlignment.Center,
    };

    private static UIElement Stat(string title, string value)
    {
        var p = new StackPanel();
        p.Children.Add(new TextBlock { Text = title, FontSize = 16, Foreground = Res("TextMuted") });
        p.Children.Add(new TextBlock { Text = value, FontSize = 26, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        return p;
    }

    private static UIElement Hint(string button, string text, Brush color, out TextBlock label)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(28, 0, 0, 0) };
        row.Children.Add(new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(19), Background = color, Child = new TextBlock { Text = button, FontSize = 20, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
        label = new TextBlock { Text = text, FontSize = 22, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Res("TextSoft") };
        row.Children.Add(label);
        return row;
    }

    /// <summary>Fills the achievements card: the latest unlocked first, then the next ones to unlock. <paramref name="loadIcon"/> loads an icon from its address.</summary>
    public void SetAchievements(AchievementSet? set, string? problem, Action<Image, string> loadIcon)
    {
        _ach.Children.Clear();
        if (set is null || set.Items.Count == 0)
        {
            _ach.Children.Add(new TextBlock { Text = AppTexts.T(problem ?? "Sem conquistas para mostrar."), FontSize = 18, Foreground = Res("TextMuted"), TextWrapping = TextWrapping.Wrap });
            return;
        }
        var showState = set.Problem != "noprogress";
        var unlocked = set.Items.Where(a => a.Unlocked).OrderByDescending(a => a.UnlockedAt ?? DateTimeOffset.MinValue).ToList();
        if (showState)
        {
            var pct = (double)unlocked.Count / set.Items.Count;
            _ach.Children.Add(new TextBlock { Text = $"{unlocked.Count} / {set.Items.Count}  ·  {(int)Math.Round(100 * pct)}%", FontSize = 20, Foreground = Res("TextSoft"), Margin = new Thickness(0, 0, 0, 8) });
            var track = new Grid { Height = 8, Margin = new Thickness(0, 0, 0, 18) };
            track.Children.Add(new Border { CornerRadius = new CornerRadius(4), Background = Rgb(0x30, 255, 255, 255) });
            var fill = new Border { CornerRadius = new CornerRadius(4), Background = Gold, HorizontalAlignment = HorizontalAlignment.Left, Width = 580 * pct };
            track.Children.Add(fill);
            _ach.Children.Add(track);
        }
        var recent = unlocked.Take(4).ToList();
        if (recent.Count > 0) _ach.Children.Add(Section(AppTexts.T("Mais recentes")));
        foreach (var a in recent) _ach.Children.Add(Row(a, true, loadIcon));
        var next = set.Items.Where(a => !a.Unlocked && !a.Hidden).OrderByDescending(a => a.RarityPercent ?? 0).Take(recent.Count > 0 ? 2 : 5).ToList();
        if (showState && next.Count > 0)
        {
            _ach.Children.Add(Section(AppTexts.T("Para desbloquear")));
            foreach (var a in next) _ach.Children.Add(Row(a, false, loadIcon));
        }
        if (!showState) foreach (var a in set.Items.Take(5)) _ach.Children.Add(Row(a, true, loadIcon));
    }

    private static UIElement Section(string text) => new TextBlock { Text = text.ToUpperInvariant(), FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Res("TextMuted"), Margin = new Thickness(0, 4, 0, 8) };

    private static UIElement Row(Achievement a, bool unlocked, Action<Image, string> loadIcon)
    {
        var icon = new Image { Width = 56, Height = 56, Stretch = Stretch.UniformToFill, Opacity = unlocked ? 1 : 0.5 };
        if (!string.IsNullOrEmpty(a.IconUrl)) loadIcon(icon, a.IconUrl);
        var iconBox = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(10), ClipToBounds = true, Background = Rgb(0x40, 255, 255, 255), Child = icon };
        var text = new StackPanel { Margin = new Thickness(16, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = a.Hidden ? AppTexts.T("Conquista oculta") : a.Name, FontSize = 20, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var desc = a.Hidden ? AppTexts.T("Continue jogando para descobrir.") : a.Description ?? "";
        if (desc.Length > 0) text.Children.Add(new TextBlock { Text = desc, FontSize = 15, Foreground = Res("TextMuted"), TextTrimming = TextTrimming.CharacterEllipsis });
        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        if (unlocked && a.UnlockedAt is { } at) right.Children.Add(new TextBlock { Text = at.LocalDateTime.ToString("dd/MM"), FontSize = 15, Foreground = Green, HorizontalAlignment = HorizontalAlignment.Right });
        if (a.RarityPercent is { } rarity) right.Children.Add(new TextBlock { Text = $"{rarity:0.#}%", FontSize = 14, Foreground = Res("TextMuted"), HorizontalAlignment = HorizontalAlignment.Right });
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(iconBox);
        Grid.SetColumn(text, 1); grid.Children.Add(text);
        Grid.SetColumn(right, 2); grid.Children.Add(right);
        return grid;
    }

    // A click on the menu must not take the focus from the game.
    private static IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0021 /* WM_MOUSEACTIVATE */) { handled = true; return new IntPtr(3); /* MA_NOACTIVATEANDEAT */ }
        return IntPtr.Zero;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    /// <summary>Shows the main entries, or (when <paramref name="parent"/> is given) its submenu: a wide Back button and one entry per row.</summary>
    private void Build(List<Item> source, Item? parent)
    {
        _open = parent;
        var sub = parent is not null;
        var list = sub ? new List<Item> { new("back", "Voltar", "\uE72B") }.Concat(parent!.Children ?? new()).ToList() : source;
        _cols = sub ? 1 : 2;
        _host.Children.Clear();
        _rows.Clear();
        _armed = null;
        if (_hintB is not null) _hintB.Text = AppTexts.T(sub ? "Voltar" : "Continuar o jogo");

        var tiles = new Grid();
        tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (!sub)
        {
            tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }
        var tileCount = Math.Max(0, list.Count - 1);
        for (var r = 0; r < (sub ? tileCount : (tileCount + 1) / 2); r++) tiles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < list.Count; i++)
        {
            var item = list[i];
            var index = i;
            var primary = i == 0;
            var label = new TextBlock { Text = AppTexts.T(_texts.TryGetValue(item.Id, out var shown) ? shown : item.Text), FontSize = primary ? 30 : 21, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, MaxWidth = primary || sub ? 560 : 250, TextTrimming = TextTrimming.CharacterEllipsis };
            var glyph = Icon(item.Glyph, primary ? 32 : 26, Res("TextSoft"), primary ? new Thickness(0, 0, 18, 0) : new Thickness(0, 0, 16, 0));
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (primary) row.HorizontalAlignment = HorizontalAlignment.Center;
            row.Children.Add(glyph); row.Children.Add(label);
            var box = new Border { Height = primary ? 92 : 78, CornerRadius = new CornerRadius(primary ? 20 : 18), Padding = new Thickness(primary ? 24 : 20, 0, 16, 0), BorderThickness = new Thickness(2), Child = row, Cursor = Cursors.Hand };
            box.MouseEnter += (_, _) => Select(index);
            box.MouseLeftButtonUp += (_, _) => Activate(index);
            if (primary)
            {
                box.Margin = new Thickness(0, 0, 0, 14);
                _host.Children.Add(box);
            }
            else
            {
                var j = i - 1;
                Grid.SetRow(box, sub ? j : j / 2); Grid.SetColumn(box, sub ? 0 : (j % 2) * 2);
                box.Margin = new Thickness(0, 0, 0, 14);
                tiles.Children.Add(box);
            }
            _rows.Add((item, box, label, glyph));
        }
        _host.Children.Add(tiles);
        _index = sub && list.Count > 1 ? 1 : 0;
        Paint();
    }

    private void CloseSubmenu()
    {
        var parent = _open;
        Build(_top, null);
        if (parent is not null) { var at = _rows.FindIndex(r => r.Item.Id == parent.Id); if (at >= 0) { _index = at; Paint(); } }
    }

    private void Paint()
    {
        for (var i = 0; i < _rows.Count; i++)
        {
            var on = i == _index;
            var primary = i == 0;
            var (item, box, label, glyph) = _rows[i];
            if (primary)
            {
                box.Background = on ? new LinearGradientBrush(Color.FromRgb(0x9B, 0xE3, 0xFF), Color.FromRgb(0x5E, 0xB8, 0xFF), 0) : (Brush)Rgb(0xD8, 0x1B, 0x26, 0x38);
                label.Foreground = on ? Rgb(255, 0x06, 0x12, 0x1E) : Brushes.White;
                glyph.Foreground = on ? Rgb(255, 0x06, 0x12, 0x1E) : Res("TextSoft");
            }
            else
            {
                box.Background = on ? Res("SurfaceHi") : Rgb(0xD0, 0x12, 0x17, 0x22);
                label.Foreground = Brushes.White;
                glyph.Foreground = on ? Res("Ring") : Res("TextSoft");
            }
            box.BorderBrush = on ? Res("Ring") : Rgb(0x30, 255, 255, 255);
            box.BorderThickness = new Thickness(on ? 3 : 2); // a thicker edge instead of a glow or a zoom: nothing can be cut off at the borders
            label.Text = AppTexts.T(_armed == item.Id ? "Aperte de novo" : _texts.TryGetValue(item.Id, out var custom) ? custom : item.Text);
        }
    }

    private void Select(int index)
    {
        if (index == _index) return;
        _index = Math.Clamp(index, 0, _rows.Count - 1);
        _armed = null;
        Paint();
        Sfx.Play("move");
    }

    private void Activate(int index)
    {
        _index = index;
        var item = _rows[index].Item;
        if (item.Id == "back" && _open is not null) { Sfx.Play("select"); CloseSubmenu(); return; }
        if (item.Children is { Count: > 0 }) { Sfx.Play("select"); Build(_top, item); return; }
        if (item.Confirm && _armed != item.Id) { _armed = item.Id; Paint(); Sfx.Play("select"); return; }
        Sfx.Play("select");
        _choose(item.Id);
    }

    /// <summary>Changes the text of an entry that stays on screen (an option that shows its state).</summary>
    public void SetText(string id, string text) { _texts[id] = text; Paint(); }

    // The first entry is the wide Continue button; the others sit in two columns under it.
    private void Move(GamepadButton direction)
    {
        var count = _rows.Count;
        if (_cols == 1)
        {
            if (direction == GamepadButton.Up) Select((_index + count - 1) % count);
            else if (direction == GamepadButton.Down) Select((_index + 1) % count);
            return;
        }
        var tiles = count - 1;
        var next = _index;
        if (_index == 0)
        {
            if (direction == GamepadButton.Down && tiles > 0) next = 1;
            else if (direction == GamepadButton.Up && tiles > 0) next = count - 1;
        }
        else
        {
            var j = _index - 1;
            switch (direction)
            {
                case GamepadButton.Left: if (j % 2 == 1) next = _index - 1; break;
                case GamepadButton.Right: if (j % 2 == 0 && _index + 1 < count) next = _index + 1; break;
                case GamepadButton.Up: next = j < 2 ? 0 : _index - 2; break;
                case GamepadButton.Down: next = j + 2 >= tiles ? (j / 2 + 1 < (tiles + 1) / 2 ? count - 1 : 0) : _index + 2; break;
            }
        }
        Select(next);
    }

    public void HandleButton(GamepadButton button)
    {
        switch (button)
        {
            case GamepadButton.Up or GamepadButton.Down or GamepadButton.Left or GamepadButton.Right: Move(button); break;
            case GamepadButton.A: Activate(_index); break;
            case GamepadButton.B: if (_open is not null) CloseSubmenu(); else _choose("resume"); break;
        }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Up: Move(GamepadButton.Up); e.Handled = true; break;
            case Key.Down: Move(GamepadButton.Down); e.Handled = true; break;
            case Key.Left: Move(GamepadButton.Left); e.Handled = true; break;
            case Key.Right: Move(GamepadButton.Right); e.Handled = true; break;
            case Key.Enter or Key.Space: Activate(_index); e.Handled = true; break;
            case Key.Escape or Key.Back: if (_open is not null) CloseSubmenu(); else _choose("resume"); e.Handled = true; break;
        }
    }
}
