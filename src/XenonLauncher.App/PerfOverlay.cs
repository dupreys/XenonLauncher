using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using XenonLauncher.Core;

namespace XenonLauncher.App;

/// <summary>The performance overlay: a small click-through, always-on-top window over the game. Four layouts (minimal, row, compact, full).</summary>
internal sealed class PerfOverlay : Window
{
    private static readonly Brush Green = Frozen("#5EE6A8"), Blue = Frozen("#6CB6FF"), Pink = Frozen("#FF7AB6"), Yellow = Frozen("#FFD84D"), Soft = Frozen("#B8C2D0");
    private readonly Border _box = new();
    private string _style = "minimal", _pos = "top-left", _size = "M";
    private PerfSampler.Snapshot? _last;

    public PerfOverlay()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        Foreground = Brushes.White;
        IsHitTestVisible = false;
        _box.Background = new SolidColorBrush(Color.FromArgb(0xB8, 0x08, 0x0B, 0x10));
        _box.CornerRadius = new CornerRadius(10);
        _box.Padding = new Thickness(12, 7, 12, 7);
        Content = _box;
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            var style = GetWindowLong(handle, -20);
            SetWindowLong(handle, -20, style | 0x80000 | 0x20 | 0x80 | 0x08000000); // layered, transparent to the mouse, tool window, no activation
        };
        SizeChanged += (_, _) => Place();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr window, int index, int value);

    private static Brush Frozen(string hex) { var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }

    public void Apply(string style, string pos, string size)
    {
        if (style == _style && pos == _pos && size == _size) return;
        _style = style; _pos = pos; _size = size;
        if (_last is not null) Update(_last);
    }

    private double Scale => _size switch { "S" => 0.85, "L" => 1.3, _ => 1.0 };

    private void Place()
    {
        var w = SystemParameters.PrimaryScreenWidth; var h = SystemParameters.PrimaryScreenHeight;
        const double margin = 16;
        Left = _pos.EndsWith("right") ? w - ActualWidth - margin : _pos == "top" ? (w - ActualWidth) / 2 : margin;
        Top = _pos.StartsWith("bottom") ? h - ActualHeight - margin : margin;
    }

    private static string Num(int value, string unit = "%") => value < 0 ? "—" : value + unit;

    private long _topAt;

    public void Update(PerfSampler.Snapshot s)
    {
        _last = s;
        if (Environment.TickCount64 - _topAt > 2000) { _topAt = Environment.TickCount64; WindowFront.KeepOnTop(new WindowInteropHelper(this).Handle); } // a game that went full screen after the counter took the top place
        var fps = s.Fps > 0 ? Math.Round(s.Fps).ToString("0") : "—";
        var items = new List<(string Label, string Value, Brush Color)>();
        switch (_style)
        {
            case "minimal": items.Add(("FPS", fps, Green)); break;
            case "row": case "compact":
                items.Add(("FPS", fps, Green)); items.Add(("CPU", Num(s.Cpu), Blue)); items.Add(("GPU", Num(s.Gpu), Pink)); items.Add(("RAM", Num(s.RamPercent), Yellow)); break;
            default:
                items.Add(("FPS", fps, Green));
                items.Add((AppTexts.T("Quadro"), s.FrameMs > 0 ? s.FrameMs.ToString("0.0") + " ms" : "—", Green));
                items.Add(("CPU", Num(s.Cpu), Blue)); items.Add(("GPU", Num(s.Gpu), Pink));
                items.Add(("RAM", $"{s.RamUsedGb:0.0} / {s.RamTotalGb:0} GB", Yellow));
                if (s.Battery >= 0) items.Add((AppTexts.T("Bateria"), s.Battery + "%" + (s.Charging ? " ⚡" : ""), Green));
                break;
        }
        var size = 20 * Scale;
        FrameworkElement content;
        if (_style is "row")
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var (label, value, color) in items)
            {
                if (row.Children.Count > 0) row.Children.Add(new TextBlock { Text = "·", Foreground = Soft, FontSize = size * 0.8, Margin = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(new TextBlock { Text = label + " ", Foreground = color, FontSize = size * 0.7, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(new TextBlock { Text = value, FontSize = size, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            }
            content = row;
        }
        else if (_style == "minimal")
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = fps, FontSize = size * 1.5, FontWeight = FontWeights.Bold, Foreground = Green, VerticalAlignment = VerticalAlignment.Bottom });
            row.Children.Add(new TextBlock { Text = " FPS", FontSize = size * 0.7, FontWeight = FontWeights.Bold, Foreground = Soft, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 3) });
            content = row;
        }
        else
        {
            var grid = new Grid { MinWidth = _style == "full" ? 210 * Scale : 130 * Scale };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (var i = 0; i < items.Count; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var label = new TextBlock { Text = items[i].Label, Foreground = items[i].Color, FontSize = size * 0.7, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 2, 18, 2), VerticalAlignment = VerticalAlignment.Center };
                var value = new TextBlock { Text = items[i].Value, FontSize = size, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 2, 0, 2) };
                Grid.SetRow(label, i); Grid.SetRow(value, i); Grid.SetColumn(value, 1);
                grid.Children.Add(label); grid.Children.Add(value);
            }
            content = grid;
        }
        if (s.Fps <= 0 && s.FpsProblem is "setup")
            content = new StackPanel { Children = { content, new TextBlock { Text = AppTexts.T("FPS: falta configurar em Configurações"), FontSize = size * 0.55, Foreground = Soft, Margin = new Thickness(0, 4, 0, 0) } } };
        _box.Child = content;
        Place();
    }
}
