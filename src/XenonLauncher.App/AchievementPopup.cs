using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using XenonLauncher.Core;

namespace XenonLauncher.App;

/// <summary>What the pop-up shows: the picture of the achievement, its name and description, and how far the game is.</summary>
internal sealed record AchievementToast(string Name, string? Description, ImageSource? Icon, string Game, double? Rarity, int Unlocked, int Total);

/// <summary>
/// The pop-up over the game when an achievement is unlocked: a click-through, always-on-top card in the look of the launcher (dark card,
/// light ring, rounded picture). It slides in, stays about 6 seconds and fades out.
/// </summary>
internal sealed class AchievementPopup : Window
{
    private readonly Border _card = new();
    private readonly string _pos;
    private readonly TranslateTransform _slide = new();

    public AchievementPopup(AchievementToast toast, string pos, int waiting)
    {
        _pos = pos;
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
        Opacity = 0;

        _card.CornerRadius = new CornerRadius(24);
        _card.Background = Frozen("#F2121722");
        _card.BorderBrush = AccentTheme.Live("AccentEdge");
        _card.BorderThickness = new Thickness(1.5);
        _card.Padding = new Thickness(16);
        _card.MinWidth = 440;
        _card.MaxWidth = 560;
        _card.Margin = new Thickness(0);
        _card.RenderTransform = _slide;
        _card.Child = Build(toast, waiting);
        Content = _card;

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

    private static Brush Res(string key) => Application.Current.TryFindResource(key) as Brush ?? Brushes.Gray;

    private UIElement Build(AchievementToast t, int waiting)
    {
        // the picture of the achievement (a trophy while there is none)
        var picture = new Border { Width = 84, Height = 84, CornerRadius = new CornerRadius(16), ClipToBounds = true, Background = Frozen("#1E2533"), VerticalAlignment = VerticalAlignment.Center };
        if (t.Icon is not null) picture.Child = new Image { Source = t.Icon, Stretch = Stretch.UniformToFill };
        else picture.Child = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 38, Foreground = AccentTheme.Live("Ring"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(new TextBlock { Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 14, Foreground = AccentTheme.Live("Ring"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        header.Children.Add(new TextBlock { Text = AppTexts.T("CONQUISTA DESBLOQUEADA"), FontSize = 12.5, FontWeight = FontWeights.Bold, Foreground = AccentTheme.Live("Ring"), VerticalAlignment = VerticalAlignment.Center });
        if (waiting > 0) header.Children.Add(new TextBlock { Text = $"  +{waiting}", FontSize = 12.5, FontWeight = FontWeights.Bold, Foreground = Frozen("#8B97A8"), VerticalAlignment = VerticalAlignment.Center });

        var text = new StackPanel { Margin = new Thickness(18, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(header);
        text.Children.Add(new TextBlock { Text = t.Name, FontSize = 22, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 0) });
        if (!string.IsNullOrWhiteSpace(t.Description))
            text.Children.Add(new TextBlock { Text = t.Description, FontSize = 15, Foreground = Frozen("#B8C2D0"), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 40, Margin = new Thickness(0, 3, 0, 0) });

        var foot = new TextBlock { FontSize = 13.5, Foreground = Frozen("#8B97A8"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 8, 0, 0) };
        foot.Inlines.Add(new System.Windows.Documents.Run(t.Game) { FontWeight = FontWeights.SemiBold, Foreground = Frozen("#D5DCE6") });
        if (t.Rarity is { } rarity) foot.Inlines.Add(new System.Windows.Documents.Run("  ·  " + AppTexts.T($"{rarity:0.#}% dos jogadores")));
        text.Children.Add(foot);
        if (t.Total > 0)
        {
            var track = new Grid { Height = 6, Margin = new Thickness(0, 8, 0, 0) };
            track.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = Frozen("#33FFFFFF") });
            var fill = new Border { CornerRadius = new CornerRadius(3), Background = AccentTheme.Live("AccentBrush"), HorizontalAlignment = HorizontalAlignment.Left };
            track.Children.Add(fill);
            track.SizeChanged += (_, e) => fill.Width = e.NewSize.Width * Math.Clamp(t.Unlocked / (double)t.Total, 0, 1);
            text.Children.Add(track);
            text.Children.Add(new TextBlock { Text = AppTexts.T($"{t.Unlocked} de {t.Total} conquistas · {(int)Math.Round(100.0 * t.Unlocked / t.Total)}%"), FontSize = 13, Foreground = Frozen("#8B97A8"), Margin = new Thickness(0, 4, 0, 0) });
        }

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(picture);
        Grid.SetColumn(text, 1); grid.Children.Add(text);
        return grid;
    }

    private void Place()
    {
        var w = SystemParameters.PrimaryScreenWidth; var h = SystemParameters.PrimaryScreenHeight;
        const double margin = 40;
        Left = _pos.EndsWith("right") ? w - ActualWidth - margin : _pos.EndsWith("left") ? margin : (w - ActualWidth) / 2;
        Top = _pos.StartsWith("top") ? margin : h - ActualHeight - (_pos == "bottom" ? 72 : margin);
    }

    /// <summary>Shows the pop-up, keeps it for <paramref name="seconds"/> and closes it; <paramref name="done"/> runs when it is gone.</summary>
    public void Run(double seconds, Action done)
    {
        var fromBottom = !_pos.StartsWith("top");
        _slide.Y = fromBottom ? 28 : -28;
        try { Show(); } catch (InvalidOperationException) { done(); return; }
        Place();
        Sfx.Play("achievement"); // the console-style jingle
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
        _slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(_slide.Y, 0, TimeSpan.FromMilliseconds(380)) { EasingFunction = ease });

        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(420)) { BeginTime = TimeSpan.FromSeconds(seconds) };
        fade.Completed += (_, _) => { try { Close(); } catch (InvalidOperationException) { } done(); };
        // the fade starts after the slide-in has finished (the first animation on Opacity is replaced, so this one starts from full opacity)
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        timer.Tick += (_, _) => { timer.Stop(); BeginAnimation(OpacityProperty, fade); };
        timer.Start();
    }
}
