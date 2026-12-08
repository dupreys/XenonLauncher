using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace XenonLauncher.App;

/// <summary>One line of the tray menu: a game (with its icon), a command, or a separator.</summary>
internal sealed record TrayEntry(string Text, ImageSource? Icon, Action? Click, bool Separator = false);

/// <summary>The menu of the tray icon, drawn in the style of the desktop mode (theme, accent colour, game icon + name) instead of the plain Windows menu.</summary>
internal sealed class TrayMenuWindow : Window
{
    private readonly ResourceDictionary _theme = new();

    public TrayMenuWindow(IReadOnlyList<TrayEntry> entries, bool light)
    {
        DesktopTheme.Apply(_theme, light, false);
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        ShowActivated = true;

        var list = new StackPanel { MinWidth = 300, MaxWidth = 420 };
        foreach (var entry in entries) list.Children.Add(entry.Separator ? Separator() : Row(entry));

        Content = new Border
        {
            Margin = new Thickness(14), Padding = new Thickness(6), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1),
            Background = (Brush)_theme["DBack"], BorderBrush = (Brush)_theme["DStroke"], Child = list,
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.45, Color = Colors.Black },
        };

        Deactivated += (_, _) => CloseSafe();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) CloseSafe(); };
    }

    private void CloseSafe() { try { Close(); } catch (InvalidOperationException) { } }

    private UIElement Separator() => new Border { Height = 1, Margin = new Thickness(8, 5, 8, 5), Background = (Brush)_theme["DStroke"] };

    private UIElement Row(TrayEntry entry)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        if (entry.Icon is not null)
            line.Children.Add(new Border
            {
                Width = 28, Height = 28, CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 0, 12, 0), ClipToBounds = true, Background = (Brush)_theme["DCard"],
                Child = new Image { Source = entry.Icon, Stretch = Stretch.UniformToFill },
            });
        line.Children.Add(new TextBlock
        {
            Text = entry.Text, FontSize = 14, Foreground = (Brush)_theme["DText"], VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 340,
        });

        var row = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(10, entry.Icon is null ? 8 : 6, 10, entry.Icon is null ? 8 : 6), Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = line };
        row.MouseEnter += (_, _) => row.Background = (Brush)_theme["DSelected"];
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        row.MouseLeftButtonUp += (_, _) =>
        {
            CloseSafe();
            try { entry.Click?.Invoke(); } catch (Exception) { }
        };
        return row;
    }

    /// <summary>Shows the menu with its bottom edge at the cursor (screen pixels), kept inside the work area.</summary>
    public void ShowAt(int pixelX, int pixelY)
    {
        var dpi = Application.Current.MainWindow is { } main ? VisualTreeHelper.GetDpi(main) : new DpiScale(1, 1);
        var x = pixelX / dpi.DpiScaleX;
        var y = pixelY / dpi.DpiScaleY;
        Left = -10000; Top = -10000; // measure first, out of sight
        Show();
        UpdateLayout();
        var area = SystemParameters.WorkArea;
        Left = Math.Max(area.Left - 10, Math.Min(x - ActualWidth / 2, area.Right - ActualWidth + 10));
        Top = Math.Max(area.Top - 10, Math.Min(y - ActualHeight + 14, area.Bottom - ActualHeight + 10));
        Activate();
    }
}
