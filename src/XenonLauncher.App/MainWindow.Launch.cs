using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace XenonLauncher.App;

// Pressing Jogar opens a small box ("Abrindo em 5 segundos") with a button to cancel; when the count ends the game starts.
public partial class MainWindow
{
    private const int LaunchSeconds = 5;
    private GameCard? _launchCard;
    private int _launchLeft;
    private IInputElement? _focusBeforeLaunch;
    private readonly DispatcherTimer _launchTick = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _launchHooked;

    private bool LaunchOpen => LaunchDialog.Visibility == Visibility.Visible;

    private void ShowLaunchDialog(GameCard card)
    {
        if (LaunchOpen) return;
        if (!_launchHooked) { _launchHooked = true; _launchTick.Tick += (_, _) => OnLaunchTick(); }
        _launchCard = card;
        _launchLeft = LaunchSeconds;
        _focusBeforeLaunch = Keyboard.FocusedElement;
        card.EnsureCoverLoaded();
        card.EnsureWideLoaded();
        LaunchCover.Source = card.Cover ?? card.Wide;
        LaunchBackdrop.Source = card.Wide ?? card.Cover;
        LaunchName.Text = card.Name;
        UpdateLaunchText();
        LaunchDialog.Visibility = Visibility.Visible;
        var bar = new System.Windows.Media.ScaleTransform(0, 1);
        LaunchBar.RenderTransform = bar;
        bar.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(LaunchSeconds)));
        Sfx.Play("open");
        LaunchCancel.Focus();
        _launchTick.Start();
    }

    private void UpdateLaunchText() =>
        LaunchCount.Text = _launchLeft == 1 ? "Abrindo em 1 segundo" : $"Abrindo em {_launchLeft} segundos";

    private void OnLaunchTick()
    {
        if (!LaunchOpen || _launchCard is null) { _launchTick.Stop(); return; }
        if (--_launchLeft > 0) { UpdateLaunchText(); return; }
        var card = _launchCard;
        CloseLaunchDialog(restoreFocus: false);
        LaunchNow(card);
        if (_detail is not null) DetailPlay.Focus(); else FocusContent();
    }

    private void CloseLaunchDialog(bool restoreFocus = true)
    {
        _launchTick.Stop();
        _launchCard = null;
        LaunchBar.RenderTransform = null;
        LaunchDialog.Visibility = Visibility.Collapsed;
        if (restoreFocus)
        {
            if (_focusBeforeLaunch is UIElement { IsVisible: true } previous) previous.Focus(); else FocusContent();
        }
    }

    private void CancelLaunch()
    {
        if (!LaunchOpen) return;
        Sfx.Play("back");
        CloseLaunchDialog();
    }

    private void OnLaunchCancelClick(object sender, RoutedEventArgs e) => CancelLaunch();
}
