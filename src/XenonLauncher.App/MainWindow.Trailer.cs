using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using XenonLauncher.Core;

namespace XenonLauncher.App;

// The trailer of the Steam store page, next to the first screenshot of the game page: a tile that plays a muted preview while it has the focus,
// and a full-screen player (with sound) when it is pressed.
public partial class MainWindow
{
    private bool TrailerOpen => TrailerOverlay.Visibility == Visibility.Visible;
    private bool _trailerPaused;

    private Button MakeTrailerTile(GameTrailer trailer)
    {
        var poster = new Image { Source = RemoteImage(trailer.ThumbUrl, 640), Stretch = Stretch.UniformToFill };
        var preview = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, IsMuted = true, Volume = 0, Stretch = Stretch.UniformToFill, Visibility = Visibility.Collapsed };
        preview.MediaOpened += (_, _) => preview.Visibility = Visibility.Visible;
        preview.MediaFailed += (_, _) => preview.Visibility = Visibility.Collapsed;
        preview.MediaEnded += (_, _) => { preview.Position = TimeSpan.Zero; preview.Play(); };
        var badge = new Border
        {
            Width = 64, Height = 64, CornerRadius = new CornerRadius(32), Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
            Child = new TextBlock { Text = "▶", FontSize = 26, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) },
        };
        var label = new TextBlock
        {
            Text = AppTexts.T("Trailer"), FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(16, 0, 0, 12),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, ShadowDepth = 1, Opacity = 0.9 },
        };
        var grid = new Grid();
        grid.Children.Add(poster); grid.Children.Add(preview); grid.Children.Add(badge); grid.Children.Add(label);
        var button = new Button { Style = (Style)FindResource("ShotTile"), Content = grid };

        void Stop()
        {
            try { preview.Stop(); preview.Close(); } catch (InvalidOperationException) { }
            preview.Visibility = Visibility.Collapsed;
            badge.Visibility = Visibility.Visible;
        }
        button.Tag = (Action)Stop;
        button.GotKeyboardFocus += (_, _) =>
        {
            KeepInView(button);
            if (TrailerOpen) return;
            try { preview.Source = new Uri(trailer.PreviewUrl); preview.Play(); badge.Visibility = Visibility.Collapsed; }
            catch (Exception ex) when (ex is InvalidOperationException or UriFormatException) { }
        };
        button.LostKeyboardFocus += (_, _) => Stop();
        button.Click += (_, _) => OpenTrailer(trailer);
        return button;
    }

    private void StopTrailerPreviews()
    {
        foreach (var tile in GalleryRow.Children.OfType<Button>()) if (tile.Tag is Action stop) stop();
    }

    private void OpenTrailer(GameTrailer trailer)
    {
        StopTrailerPreviews();
        try
        {
            TrailerPlayer.Source = new Uri(trailer.VideoUrl);
            TrailerPlayer.IsMuted = false;
            TrailerPlayer.Volume = 0.8;
            TrailerOverlay.Visibility = Visibility.Visible;
            TrailerPlayer.Play();
            _trailerPaused = false;
            TrailerHint.Text = AppTexts.T("A pausa   ·   ◀ ▶ avançam   ·   B fecha");
        }
        catch (Exception ex) when (ex is InvalidOperationException or UriFormatException) { CloseTrailer(); Say("Não consegui abrir o trailer."); }
    }

    private void CloseTrailer()
    {
        try { TrailerPlayer.Stop(); TrailerPlayer.Close(); } catch (InvalidOperationException) { }
        TrailerPlayer.Source = null;
        TrailerOverlay.Visibility = Visibility.Collapsed;
        RefocusSoon();
    }

    private void OnTrailerFailed(object sender, ExceptionRoutedEventArgs e) { if (TrailerOpen) { CloseTrailer(); Say("Não consegui reproduzir o trailer."); } }

    private void OnTrailerEnded(object sender, RoutedEventArgs e) { if (TrailerOpen) CloseTrailer(); }

    private void SeekTrailer(double seconds)
    {
        var span = TrailerPlayer.NaturalDuration.HasTimeSpan ? TrailerPlayer.NaturalDuration.TimeSpan : TimeSpan.MaxValue;
        var target = TrailerPlayer.Position + TimeSpan.FromSeconds(seconds);
        TrailerPlayer.Position = target < TimeSpan.Zero ? TimeSpan.Zero : target > span ? span : target;
    }

    private void TogglePauseTrailer()
    {
        _trailerPaused = !_trailerPaused;
        if (_trailerPaused) TrailerPlayer.Pause(); else TrailerPlayer.Play();
    }

    private void HandleTrailerButton(GamepadButton button)
    {
        switch (button)
        {
            case GamepadButton.B: CloseTrailer(); break;
            case GamepadButton.A: TogglePauseTrailer(); break;
            case GamepadButton.Left: SeekTrailer(-10); break;
            case GamepadButton.Right: SeekTrailer(10); break;
        }
    }
}
