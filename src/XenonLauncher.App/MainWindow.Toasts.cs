using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace XenonLauncher.App;

// Notification cards: each new note of the bell also slides in at the top-right corner for a few seconds, with an icon and a colour for its kind.
public partial class MainWindow
{
    private enum ToastKind { Info, Download, Update, Success, Achievement, Error }

    private const int MaxToasts = 3;
    private const double ToastSeconds = 5;
    private readonly Queue<Note> _toastQueue = new();
    private int _toastsShown;

    private void HookToasts() =>
        _notes.Added += note => Dispatcher.BeginInvoke(new Action(() =>
        {
            _toastQueue.Enqueue(note);
            while (_toastQueue.Count > 6) _toastQueue.Dequeue(); // a burst of "new game" notes must not run for a minute
            DrainToasts();
        }));

    private static ToastKind KindOf(Note note)
    {
        var t = (note.Title + " " + note.Text).ToLowerInvariant();
        if (t.Contains("conquista") || t.Contains("troféu")) return ToastKind.Achievement;
        if (t.Contains("cancelad") || t.Contains("não consegui") || t.Contains("falhou") || t.Contains("erro")) return ToastKind.Error;
        if (t.Contains("atualização") || t.Contains("novidades")) return ToastKind.Update;
        if (t.Contains("download") || t.Contains("instalação") || t.Contains("baixad")) return ToastKind.Download;
        if (t.Contains("conectada") || t.Contains("pronta") || t.Contains("atualizadas") || t.Contains("adicionado")) return ToastKind.Success;
        return ToastKind.Info;
    }

    private static (string Color, string Icon) Look(ToastKind kind) => kind switch
    {
        ToastKind.Download => ("#5EE6A8", "IcoDownload"),
        ToastKind.Update => ("#A58BFF", "IcoRefresh"),
        ToastKind.Success => ("#5EE6A8", "IcoCheck"),
        ToastKind.Achievement => ("#FFC857", "IcoTrophy"),
        ToastKind.Error => ("#FF7A8A", "IcoAlert"),
        _ => (AccentTheme.Of(App.Settings.AccentColor).Main, "IcoInfo"),
    };

    private void DrainToasts()
    {
        if (Splash.Visibility == Visibility.Visible) return; // they wait for the opening animation to end
        while (_toastsShown < MaxToasts && _toastQueue.Count > 0) ShowToast(_toastQueue.Dequeue());
    }

    private void ShowToast(Note note)
    {
        var (hex, icon) = Look(KindOf(note));
        var color = (Color)ColorConverter.ConvertFromString(hex);
        var accent = new SolidColorBrush(color);

        var badge = new Border
        {
            Width = 54, Height = 54, CornerRadius = new CornerRadius(17), VerticalAlignment = VerticalAlignment.Top,
            Background = new SolidColorBrush(Color.FromArgb(0x30, color.R, color.G, color.B)),
            Child = new Ico { Width = 28, Height = 28, Foreground = accent, Data = (Geometry)FindResource(icon) },
        };
        var texts = new StackPanel { Margin = new Thickness(16, 2, 0, 0) };
        texts.Children.Add(new TextBlock { Text = note.Title, FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Text"), TextTrimming = TextTrimming.CharacterEllipsis });
        texts.Children.Add(new TextBlock
        {
            Text = note.Text, FontSize = 16, Foreground = (Brush)FindResource("TextSoft"), TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 44, Margin = new Thickness(0, 3, 0, 0),
        });
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(texts, 1);
        row.Children.Add(badge);
        row.Children.Add(texts);

        var time = new ScaleTransform(1, 1);
        var timeBar = new Border
        {
            Height = 3, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 14, 0, 0), Background = accent, Opacity = 0.7,
            HorizontalAlignment = HorizontalAlignment.Stretch, RenderTransform = time, RenderTransformOrigin = new Point(0, 0.5),
        };
        var body = new StackPanel();
        body.Children.Add(row);
        body.Children.Add(timeBar);

        var slide = new TranslateTransform(560, 0);
        var card = new Border
        {
            Width = 470, CornerRadius = new CornerRadius(24), Padding = new Thickness(16, 16, 18, 14), Margin = new Thickness(0, 0, 0, 12),
            Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x10, 0x17, 0x22)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x70, color.R, color.G, color.B)), BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect { Color = color, BlurRadius = 30, ShadowDepth = 0, Opacity = 0.3 },
            RenderTransform = slide, Opacity = 0, Child = body,
        };
        ToastHost.Children.Add(card);
        _toastsShown++;

        var hold = TimeSpan.FromSeconds(ToastSeconds);
        var inT = TimeSpan.FromMilliseconds(380);
        var outT = TimeSpan.FromMilliseconds(260);
        var x = new DoubleAnimationUsingKeyFrames();
        x.KeyFrames.Add(new EasingDoubleKeyFrame(560, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        x.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(inT), new CubicEase { EasingMode = EasingMode.EaseOut }));
        x.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(inT + hold)));
        x.KeyFrames.Add(new EasingDoubleKeyFrame(560, KeyTime.FromTimeSpan(inT + hold + outT), new CubicEase { EasingMode = EasingMode.EaseIn }));
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fade.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(inT)));
        fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(inT + hold)));
        fade.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(inT + hold + outT)));
        x.Completed += (_, _) =>
        {
            ToastHost.Children.Remove(card);
            _toastsShown--;
            DrainToasts();
        };
        time.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 0, hold) { BeginTime = inT });
        card.BeginAnimation(OpacityProperty, fade);
        slide.BeginAnimation(TranslateTransform.XProperty, x);
    }
}
