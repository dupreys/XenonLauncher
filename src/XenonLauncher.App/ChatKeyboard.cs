using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace XenonLauncher.App;

/// <summary>
/// The launcher's keyboard for the Steam chat. It is a separate window that never takes the focus, so the chat keeps it and the
/// keys are typed into the chat. It is steered with the controller (the launcher itself is not in front while the chat is open).
/// The mouse (or the stick when Steam turns it into a mouse while its window is in front) clicks the keys too.
/// D-pad moves, A types, X erases, Y adds a space, RT switches capitals, Menu hides or shows the keyboard, B closes the chat.
/// </summary>
internal sealed class ChatKeyboard : Window
{
    private static readonly string[][] Layout =
    {
        new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "⌫" },
        new[] { "q", "w", "e", "r", "t", "y", "u", "i", "o", "p" },
        new[] { "a", "s", "d", "f", "g", "h", "j", "k", "l", "ç" },
        new[] { "⇧", "z", "x", "c", "v", "b", "n", "m", "-", ".", "?" },
        new[] { "abc", "espaço", "enviar", "ocultar", "fechar chat" },
    };

    private const int HeightDip = 400;
    private readonly IntPtr _chat;
    private readonly Action _closed;
    private readonly List<(Border Box, TextBlock Label, string Key)>[] _rows;
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private int _row = 1, _col;
    private bool _shift, _caps, _hidden, _done;
    private IntPtr _handle;

    public ChatKeyboard(IntPtr chat, Action closed)
    {
        _chat = chat;
        _closed = closed;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Background = new LinearGradientBrush(Color.FromRgb(0x10, 0x1A, 0x2A), Color.FromRgb(0x06, 0x08, 0x0C), 90);
        Focusable = false;

        var rows = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(90, 0, 90, 0) };
        _rows = new List<(Border, TextBlock, string)>[Layout.Length];
        const double total = 11.5; // every row fills the width: the keys have a weight and the shorter rows get empty sides
        for (var r = 0; r < Layout.Length; r++)
        {
            _rows[r] = new();
            var line = new Grid();
            var weights = Layout[r].Select(k => k switch
            {
                "espaço" => 4.2, "abc" or "enviar" or "ocultar" => 1.8, "fechar chat" => 1.9, "⌫" or "⇧" => 1.5, _ => 1.0,
            }).ToList();
            var side = (total - weights.Sum()) / 2;
            var offset = side > 0.01 ? 1 : 0;
            if (offset == 1) line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(side, GridUnitType.Star) });
            for (var k = 0; k < Layout[r].Length; k++)
            {
                var key = Layout[r][k];
                var label = new TextBlock { Text = key, FontSize = 24, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var box = new Border { Height = 60, Margin = new Thickness(5), CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1.5), Child = label };
                int rowIndex = r, colIndex = _rows[r].Count;
                box.MouseEnter += (_, _) => { _row = rowIndex; _col = colIndex; Paint(); };
                box.MouseLeftButtonDown += (_, e) => { _row = rowIndex; _col = colIndex; Press(key); Paint(); e.Handled = true; };
                _rows[r].Add((box, label, key));
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(weights[k], GridUnitType.Star) });
                Grid.SetColumn(box, k + offset);
                line.Children.Add(box);
            }
            if (offset == 1) line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(side, GridUnitType.Star) });
            rows.Children.Add(line);
        }
        rows.Children.Add(new TextBlock
        {
            Text = "A digitar   ·   X apagar   ·   Y espaço   ·   RT maiúsculas   ·   Menu mostrar/ocultar   ·   B fechar   ·   ou use o analógico e o A como mouse",
            FontSize = 15, Foreground = (Brush)Application.Current.FindResource("TextSoft"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0),
        });
        Content = rows;
        Paint();

        SourceInitialized += (_, _) =>
        {
            _handle = new WindowInteropHelper(this).Handle;
            ChatWindows.NoActivate(_handle);
        };
        Loaded += (_, _) => Fit();
        _watch.Tick += (_, _) => { if (!ChatWindows.Exists(_chat)) Finish(); };
    }

    public void Start()
    {
        Show();
        _watch.Start();
        Fit();
    }

    /// <summary>The chat takes the whole screen above the keyboard, or the whole screen when the keyboard is hidden.</summary>
    private void Fit()
    {
        if (_handle == IntPtr.Zero) return;
        var (x, y, width, height) = ChatWindows.WorkArea(_chat);
        var keyboard = (int)(HeightDip * ChatWindows.Scale(_handle));
        if (_hidden)
        {
            Hide();
            ChatWindows.Maximize(_chat);
            return;
        }
        ChatWindows.Place(_chat, x, y, width, height - keyboard);
        ChatWindows.PlaceKeyboard(_handle, x, y + height - keyboard, width, keyboard);
        if (!IsVisible) Show();
    }

    private void Finish()
    {
        if (_done) return;
        _done = true;
        _watch.Stop();
        Close();
        _closed();
    }

    public void Handle(GamepadButton button)
    {
        if (_done) return;
        if (!ChatWindows.Exists(_chat)) { Finish(); return; }
        switch (button)
        {
            case GamepadButton.Start:
            case GamepadButton.Select:
                _hidden = !_hidden;
                Fit();
                return;
            case GamepadButton.B:
                ChatWindows.Close(_chat);
                Finish();
                return;
        }
        if (_hidden) return; // with the keyboard hidden the chat is only to be read
        switch (button)
        {
            case GamepadButton.Left: _col = Math.Max(0, _col - 1); break;
            case GamepadButton.Right: _col = Math.Min(_rows[_row].Count - 1, _col + 1); break;
            case GamepadButton.Up: _row = Math.Max(0, _row - 1); _col = Math.Min(_col, _rows[_row].Count - 1); break;
            case GamepadButton.Down: _row = Math.Min(_rows.Length - 1, _row + 1); _col = Math.Min(_col, _rows[_row].Count - 1); break;
            case GamepadButton.A: Press(_rows[_row][_col].Key); break;
            case GamepadButton.X: Send(() => ChatWindows.PressKey(8)); break;
            case GamepadButton.Y: Send(() => ChatWindows.TypeText(" ")); break;
            case GamepadButton.RightTrigger: _caps = !_caps; break;
        }
        Paint();
    }

    private void Press(string key)
    {
        switch (key)
        {
            case "⌫": Send(() => ChatWindows.PressKey(8)); break;
            case "⇧": _shift = !_shift; break;
            case "abc": _caps = !_caps; break;
            case "espaço": Send(() => ChatWindows.TypeText(" ")); break;
            case "enviar": Send(() => ChatWindows.PressKey(13)); break;
            case "ocultar": _hidden = true; Fit(); break;
            case "fechar chat": ChatWindows.Close(_chat); Finish(); break;
            default:
                var text = _shift || _caps ? key.ToUpperInvariant() : key;
                Send(() => ChatWindows.TypeText(text));
                _shift = false;
                break;
        }
    }

    /// <summary>Only types while the chat is in front (so nothing goes to another program by mistake).</summary>
    private void Send(Action action)
    {
        if (!ChatWindows.IsInFront(_chat)) { WindowFront.BringToFront(_chat); Fit(); }
        action();
    }

    private void Paint()
    {
        var ring = (Brush)Application.Current.FindResource("Ring");
        var glass = new SolidColorBrush(Color.FromArgb(0x99, 0x12, 0x17, 0x22));
        var line = new SolidColorBrush(Color.FromArgb(0x1F, 255, 255, 255));
        var picked = new SolidColorBrush(Color.FromRgb(0x33, 0x50, 0x7A));
        var glow = (System.Windows.Media.Effects.Effect)Application.Current.FindResource("GlowSoft");
        for (var r = 0; r < _rows.Length; r++)
            for (var c = 0; c < _rows[r].Count; c++)
            {
                var (box, label, key) = _rows[r][c];
                var selected = r == _row && c == _col;
                box.BorderBrush = selected ? ring : line;
                box.Background = selected ? picked : glass;
                box.Effect = selected ? glow : null;
                label.Text = key.Length == 1 && char.IsLetter(key[0]) && (_shift || _caps) ? key.ToUpperInvariant()
                    : key == "abc" ? (_caps ? "ABC" : "abc") : key;
            }
    }
}
