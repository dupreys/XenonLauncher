using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using XenonLauncher.Core;

namespace XenonLauncher.App;

/// <summary>
/// The menu over a running game (Select + Start held): a borderless, always-on-top window with a panel on the left, the paused game still
/// visible behind it. The launcher itself stays where it was. The controller is read by the launcher's poller, which passes the buttons here.
/// </summary>
internal sealed class InGameMenu : Window
{
    internal sealed record Item(string Id, string Text, string Glyph, bool Confirm = false);

    private readonly List<(Item Item, Border Box, TextBlock Label)> _rows = new();
    private readonly Action<string> _choose;
    private int _index;
    private string? _armed;

    public IntPtr Handle => new WindowInteropHelper(this).Handle;

    public InGameMenu(string gameName, IEnumerable<Item> items, double scale, Action<string> choose)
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
        // the game stays visible: only a dark fade on the left, where the panel is
        root.Children.Add(new System.Windows.Shapes.Rectangle
        {
            IsHitTestVisible = false,
            Fill = new LinearGradientBrush(new GradientStopCollection
            {
                new GradientStop(Color.FromArgb(0xE6, 0x06, 0x08, 0x0C), 0),
                new GradientStop(Color.FromArgb(0xB0, 0x06, 0x08, 0x0C), 0.35),
                new GradientStop(Color.FromArgb(0x00, 0x06, 0x08, 0x0C), 0.7),
            }, new Point(0, 0), new Point(1, 0)),
        });

        var panel = new StackPanel { Width = 520, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(80, 0, 0, 0) };
        panel.Children.Add(new TextBlock { Text = "XENON", FontSize = 20, FontWeight = FontWeights.Bold, Foreground = (Brush)Application.Current.FindResource("Ring"), Margin = new Thickness(0, 0, 0, 6) });
        panel.Children.Add(new TextBlock { Text = gameName, FontSize = 38, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 4) });
        panel.Children.Add(new TextBlock { Text = AppTexts.T("Jogo pausado"), FontSize = 20, Foreground = (Brush)Application.Current.FindResource("TextMuted"), Margin = new Thickness(0, 0, 0, 26) });

        foreach (var item in items)
        {
            var label = new TextBlock { Text = AppTexts.T(item.Text), FontSize = 26, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
            var glyph = new TextBlock
            {
                Text = item.Glyph, FontFamily = (FontFamily)Application.Current.FindResource("IconFont"), FontSize = 26, Width = 34,
                VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)Application.Current.FindResource("TextSoft"),
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(glyph); row.Children.Add(label);
            var box = new Border { Height = 72, CornerRadius = new CornerRadius(18), Padding = new Thickness(24, 0, 24, 0), Margin = new Thickness(0, 0, 0, 12), BorderThickness = new Thickness(2), Child = row, Cursor = Cursors.Hand };
            var index = _rows.Count;
            box.MouseEnter += (_, _) => Select(index);
            box.MouseLeftButtonUp += (_, _) => Activate(index);
            _rows.Add((item, box, label));
            panel.Children.Add(box);
        }
        panel.Children.Add(new TextBlock { Text = AppTexts.T("A seleciona  ·  B continua o jogo"), FontSize = 18, Foreground = (Brush)Application.Current.FindResource("TextMuted"), Margin = new Thickness(4, 14, 0, 0) });
        panel.LayoutTransform = new ScaleTransform(scale, scale);
        root.Children.Add(panel);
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

    // A click on the menu must not take the focus from the game.
    private static IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0021 /* WM_MOUSEACTIVATE */) { handled = true; return new IntPtr(3); /* MA_NOACTIVATEANDEAT */ }
        return IntPtr.Zero;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    private void Paint()
    {
        for (var i = 0; i < _rows.Count; i++)
        {
            var on = i == _index;
            var (item, box, label) = _rows[i];
            box.Background = on ? (Brush)Application.Current.FindResource("SurfaceHi") : new SolidColorBrush(Color.FromArgb(0xD0, 0x12, 0x17, 0x22));
            box.BorderBrush = on ? (Brush)Application.Current.FindResource("Ring") : new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
            box.Effect = on ? new DropShadowEffect { Color = Color.FromRgb(0x9B, 0xE3, 0xFF), BlurRadius = 18, ShadowDepth = 0, Opacity = 0.45 } : null;
            label.Text = AppTexts.T(_armed == item.Id ? "Aperte de novo" : item.Text);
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
        if (item.Confirm && _armed != item.Id) { _armed = item.Id; Paint(); Sfx.Play("select"); return; }
        Sfx.Play("select");
        _choose(item.Id);
    }

    public void HandleButton(GamepadButton button)
    {
        switch (button)
        {
            case GamepadButton.Up: Select((_index + _rows.Count - 1) % _rows.Count); break;
            case GamepadButton.Down: Select((_index + 1) % _rows.Count); break;
            case GamepadButton.A: Activate(_index); break;
            case GamepadButton.B: _choose("resume"); break;
        }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Up: Select((_index + _rows.Count - 1) % _rows.Count); e.Handled = true; break;
            case Key.Down: Select((_index + 1) % _rows.Count); e.Handled = true; break;
            case Key.Enter or Key.Space: Activate(_index); e.Handled = true; break;
            case Key.Escape or Key.Back: _choose("resume"); e.Handled = true; break;
        }
    }
}
