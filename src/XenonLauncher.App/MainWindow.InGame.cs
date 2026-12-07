using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using XenonLauncher.Core;

namespace XenonLauncher.App;

// Select + Start held while a game is in front: the game is paused (frozen and muted) and the menu opens over it (InGameMenu), the launcher
// staying where it was. If that overlay window cannot get the screen (some full-screen setups), the launcher's own full-screen panel
// (InGamePanel) takes its place, so a paused game is never left without a menu. "Voltar à biblioteca" is the only way to the launcher.
public partial class MainWindow
{
    private GameRun? _igRun;
    private string? _igArmed;
    private InGameMenu? _igOverlay;
    private bool InGameOpen => InGamePanel.Visibility == Visibility.Visible;

    private async void OnInGameCombo()
    {
        var running = _runs.Values.Where(r => r.Running && !r.Suspended && !r.Stopping).ToList();
        XboxMode.Note($"Select + Start segurados: jogos abertos={_runs.Count}, rodando={running.Count}, jogo na frente={_gameInFront}, launcher ativo={IsActive}, menu={Cfg.InGameMenu}");
        if (!Cfg.InGameMenu || InGameOpen || _igOverlay is not null || SplashActive || running.Count == 0) return;
        if (IsActive && !_gameInFront) return; // the launcher itself is in front: nothing to pause
        var run = running.OrderByDescending(r => r.Started).First();
        _igRun = run;
        _igArmed = null;
        Sfx.Play("open");
        _gameInFront = false; // the menu now owns the controller, the game stays in front but is frozen a moment later

        var screen = Math.Min(SystemParameters.PrimaryScreenWidth / 1920.0, SystemParameters.PrimaryScreenHeight / 1080.0);
        var scale = Math.Clamp(screen * Cfg.UiScale / 200.0, 0.5, 2.5);
        var overlay = new InGameMenu(run.Card.Name, new List<InGameMenu.Item>
        {
            new("resume", "Continuar o jogo", ""),
            new("library", "Voltar à biblioteca", ""),
            new("close", "Fechar o jogo", ""),
            new("kill", "Forçar fechamento", "", Confirm: true),
            new("sleep", "Suspender", ""),
            new("restart", "Reiniciar", "", Confirm: true),
            new("shutdown", "Desligar", "", Confirm: true),
        }, scale, action => OnInGameChoice(action));
        overlay.Closed += (_, _) => { if (ReferenceEquals(_igOverlay, overlay)) _igOverlay = null; };
        _igOverlay = overlay;
        try { overlay.Show(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            XboxMode.Log("Não consegui abrir o menu sobre o jogo: " + ex.Message);
            _igOverlay = null;
            await SuspendRunAsync(run, announce: false);
            OpenInGamePanel(run);
            return;
        }
        XboxMode.Log("Menu sobre o jogo aberto.");

        // As in the Scarlett launcher: the menu is shown first, and only when it is really on screen the game is frozen and muted.
        await Task.Delay(120);
        if (!ReferenceEquals(_igOverlay, overlay)) return; // closed meanwhile
        if (!overlay.IsVisible)
        {
            // The overlay did not make it to the screen (exclusive full screen): the launcher's own panel takes its place.
            XboxMode.Log("O menu sobre o jogo não apareceu: usando o painel do launcher.");
            _igOverlay = null;
            overlay.Close();
            await SuspendRunAsync(run, announce: false);
            OpenInGamePanel(run);
            return;
        }
        await SuspendRunAsync(run, announce: false);
    }

    private void OpenInGamePanel(GameRun run)
    {
        ResetInGameTexts();
        IgTitle.Text = run.Card.Name;
        BringLauncherToFront(attachInput: false); // the game is frozen
        Translator.Refresh(InGamePanel);
        InGamePanel.Visibility = Visibility.Visible;
        IgResume.Focus();
    }

    private void ResetInGameTexts()
    {
        IgKill.Content = AppTexts.T("Forçar fechamento");
        IgRestart.Content = AppTexts.T("Reiniciar");
        IgShutdown.Content = AppTexts.T("Desligar");
    }

    private void CloseInGameMenu(bool resume)
    {
        if (!InGameOpen) return;
        var run = _igRun;
        InGamePanel.Visibility = Visibility.Collapsed;
        if (resume && run is not null && _runs.ContainsKey(run.Card.Key)) _ = ResumeRunAsync(run, toFront: true);
        else FocusContent();
    }

    private void OnInGameAction(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string action }) return;
        if (action is "kill" or "restart" or "shutdown" && _igArmed != action)
        {
            _igArmed = action; // something that cannot be undone: ask once more
            ResetInGameTexts();
            ((Button)sender).Content = AppTexts.T("Aperte de novo");
            return;
        }
        OnInGameChoice(action);
    }

    private async void OnInGameChoice(string action)
    {
        if (_igRun is not { } run) return;
        try
        {
            // the menu closes first (overlay or panel), then the action runs
            if (action is not ("sleep" or "restart" or "shutdown"))
            {
                var overlay = _igOverlay;
                _igOverlay = null;
                overlay?.Close();
                InGamePanel.Visibility = Visibility.Collapsed;
            }
            switch (action)
            {
                case "resume": await ResumeRunAsync(run, toFront: true); break;
                case "library":
                    BringLauncherToFront(attachInput: false); // the game is frozen: its input queue must not be joined
                    Say($"{run.Card.Name} está pausado. Aperte Continuar para voltar.");
                    break;
                case "close": await StopGameAsync(run); break;
                case "kill": await ForceStopAsync(run); BringLauncherToFront(); break;
                case "sleep": SetSuspendState(false, false, false); break;
                case "restart": Process.Start(new ProcessStartInfo("shutdown", "/r /t 0") { CreateNoWindow = true, UseShellExecute = false }); break;
                case "shutdown": Process.Start(new ProcessStartInfo("shutdown", "/s /t 0") { CreateNoWindow = true, UseShellExecute = false }); break;
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { Say("Não consegui executar essa ação."); }
    }
}
