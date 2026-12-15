using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using XenonLauncher.Core;

namespace XenonLauncher.App;

/// <summary>"The PC is going to sleep": a click-through card in the middle of the screen (over the game too) with the seconds that are left.</summary>
internal sealed class IdleSleepNotice : Window
{
    private readonly TextBlock _seconds = new();
    private readonly Border _fill = new();
    private readonly Grid _track = new();

    public IdleSleepNotice()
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

        var icon = new Border
        {
            Width = 84, Height = 84, CornerRadius = new CornerRadius(42), Background = Frozen("#1E2533"), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 38, Foreground = AccentTheme.Live("Ring"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        _seconds.FontSize = 15; _seconds.Foreground = AccentTheme.Live("Ring"); _seconds.FontWeight = FontWeights.SemiBold; _seconds.Margin = new Thickness(0, 10, 0, 0);
        _track.Height = 6; _track.Margin = new Thickness(0, 8, 0, 0);
        _track.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = Frozen("#33FFFFFF") });
        _fill.CornerRadius = new CornerRadius(3); _fill.Background = AccentTheme.Live("AccentBrush"); _fill.HorizontalAlignment = HorizontalAlignment.Left;
        _track.Children.Add(_fill);

        var text = new StackPanel { Margin = new Thickness(20, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Width = 360 };
        text.Children.Add(new TextBlock { Text = AppTexts.T("O PC vai dormir"), FontSize = 24, FontWeight = FontWeights.Bold });
        text.Children.Add(new TextBlock { Text = AppTexts.T("Sem atividade. Aperte um botão ou mexa o mouse para continuar."), FontSize = 15, Foreground = Frozen("#B8C2D0"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        text.Children.Add(_seconds);
        text.Children.Add(_track);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(icon);
        Grid.SetColumn(text, 1); grid.Children.Add(text);

        Content = new Border
        {
            CornerRadius = new CornerRadius(26), Background = Frozen("#F2121722"), BorderBrush = AccentTheme.Live("AccentEdge"), BorderThickness = new Thickness(1.5), Padding = new Thickness(22), Child = grid,
        };
        _track.SizeChanged += (_, _) => SetFraction(_fraction);
        SizeChanged += (_, _) =>
        {
            Left = (SystemParameters.PrimaryScreenWidth - ActualWidth) / 2;
            Top = (SystemParameters.PrimaryScreenHeight - ActualHeight) / 2;
        };
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            var style = GetWindowLong(handle, -20);
            SetWindowLong(handle, -20, style | 0x80000 | 0x20 | 0x80 | 0x08000000); // layered, click-through, tool window, no activation
        };
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr window, int index, int value);

    private static Brush Frozen(string hex) { var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }

    private double _fraction = 1;

    private void SetFraction(double fraction)
    {
        _fraction = Math.Clamp(fraction, 0, 1);
        _fill.Width = _track.ActualWidth * _fraction;
    }

    public void Update(int secondsLeft, double fraction)
    {
        _seconds.Text = AppTexts.T($"Dormindo em {secondsLeft} s");
        SetFraction(fraction);
        if (!IsVisible) { try { Show(); } catch (InvalidOperationException) { } }
    }
}
