using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using XenonLauncher.Core;

namespace XenonLauncher.App;

/// <summary>A small card at the bottom of the screen (over a game too) that says the controller mouse was turned on or off. Never takes the focus.</summary>
internal sealed class MouseModeToast : Window
{
    private static MouseModeToast? _current;

    public static void Show(bool on, string hint)
    {
        _current?.Close();
        _current = new MouseModeToast(on, hint);
        _current.Show();
    }

    private MouseModeToast(bool on, string hint)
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

        var text = new StackPanel { Margin = new Thickness(16, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = AppTexts.T(on ? "Controle como mouse: ligado" : "Controle como mouse: desligado"), FontSize = 20, FontWeight = FontWeights.Bold });
        if (hint.Length > 0)
            text.Children.Add(new TextBlock { Text = hint, FontSize = 14, Foreground = Frozen("#B8C2D0"), Margin = new Thickness(0, 3, 0, 0) });
        var icon = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 30, Foreground = (on ? AccentTheme.Live("Ring") : Frozen("#8A93A3")), VerticalAlignment = VerticalAlignment.Center };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(icon);
        row.Children.Add(text);
        Content = new Border { CornerRadius = new CornerRadius(22), Background = Frozen("#F2121722"), BorderBrush = AccentTheme.Live("AccentEdge"), BorderThickness = new Thickness(1.5), Padding = new Thickness(22, 14, 26, 14), Child = row };

        SourceInitialized += (_, _) => ChatWindows.NoActivate(new WindowInteropHelper(this).Handle);
        SizeChanged += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            Left = area.Left + (area.Width - ActualWidth) / 2;
            Top = area.Bottom - ActualHeight - 48;
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(on ? 4200 : 2200) };
        timer.Tick += (_, _) => { timer.Stop(); Close(); };
        timer.Start();
        Closed += (_, _) => { timer.Stop(); if (_current == this) _current = null; };
    }

    private static Brush Frozen(string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }
}
