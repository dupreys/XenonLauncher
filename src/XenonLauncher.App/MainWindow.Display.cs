using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace XenonLauncher.App;

// Changing the screen mode: it is tried first and the box "Manter esta resolução?" counts 15 seconds; without an answer
// (or on Reverter / B) the old mode comes back, so a mode the monitor cannot show never leaves the screen black.
public partial class MainWindow
{
    private const int DisplaySeconds = 15;
    private DisplayMode _displayTrial;
    private int _displayLeft;
    private IInputElement? _focusBeforeDisplay;
    private readonly DispatcherTimer _displayTick = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _displayHooked;

    private bool DisplayOpen => DisplayConfirm.Visibility == Visibility.Visible;

    private void TryDisplayMode(DisplayMode mode)
    {
        if (DisplayOpen) return;
        if (DisplayModes.Current() is { } now && now == mode) { Say("Essa já é a resolução atual."); return; }
        if (!DisplayModes.Try(mode)) { DisplayModes.Revert(); Say("O monitor não aceitou essa resolução."); return; }
        if (!_displayHooked) { _displayHooked = true; _displayTick.Tick += (_, _) => OnDisplayTick(); }
        _displayTrial = mode;
        _displayLeft = DisplaySeconds;
        _focusBeforeDisplay = Keyboard.FocusedElement;
        UpdateDisplayText();
        DisplayConfirm.Visibility = Visibility.Visible;
        DisplayRevert.Focus();
        _displayTick.Start();
    }

    private void UpdateDisplayText() =>
        DisplayCount.Text = $"{_displayTrial}\nVoltando à resolução anterior em {_displayLeft} s se você não confirmar.";

    private void OnDisplayTick()
    {
        if (!DisplayOpen) { _displayTick.Stop(); return; }
        if (--_displayLeft > 0) { UpdateDisplayText(); return; }
        RevertDisplay(auto: true);
    }

    private void CloseDisplayConfirm()
    {
        _displayTick.Stop();
        DisplayConfirm.Visibility = Visibility.Collapsed;
        if (_focusBeforeDisplay is UIElement { IsVisible: true } previous) previous.Focus(); else FocusContent();
        if (_section == "System") Rebuild(_rowIndex);
    }

    private void RevertDisplay(bool auto = false)
    {
        if (!DisplayOpen) return;
        DisplayModes.Revert();
        CloseDisplayConfirm();
        Say(auto ? "Sem resposta: voltei à resolução anterior." : "Resolução anterior restaurada.");
    }

    private void OnDisplayKeep(object sender, RoutedEventArgs e)
    {
        if (!DisplayOpen) return;
        DisplayModes.Keep(_displayTrial);
        CloseDisplayConfirm();
        Say("Resolução mantida.");
    }

    private void OnDisplayRevert(object sender, RoutedEventArgs e) => RevertDisplay();
}
