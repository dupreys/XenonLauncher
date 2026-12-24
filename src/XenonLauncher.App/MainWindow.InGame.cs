using System.Diagnostics;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using XenonLauncher.Core;
using XenonLauncher.Core.Epic;
using XenonLauncher.Core.GameAchievements;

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
        var run = (_frontRun is { } fr && running.Contains(fr)) ? fr : running.OrderBy(r => r.IsApp).ThenByDescending(r => r.Started).First();
        _igRun = run;
        _igArmed = null;
        Sfx.Play("open");
        _gameInFront = false; // the menu now owns the controller, the game stays in front but is frozen a moment later

        var items = new List<InGameMenu.Item>
        {
            new("resume", run.IsApp ? "Continuar o aplicativo" : "Continuar o jogo", "\uE768"),
            new("suspend", "Suspender jogo", "\uE769"),
            new("library", "Voltar à biblioteca", "\uE8F1"),
            new("close", run.IsApp ? "Fechar o aplicativo" : "Fechar o jogo", "\uE711"),
            new("kill", "Forçar fechamento", "\uE7BA", Confirm: true),
            new("fpsmenu", "Contador de FPS", "\uE9D9", Children: new List<InGameMenu.Item>
            {
                new("fps", FpsToggleText(), "\uE9D9", Keep: true),
                new("fpsformat", FpsFormatText(), "\uE8A1", Keep: true),
            }),
            new("power", "Energia", "\uE7E8", Children: new List<InGameMenu.Item>
            {
                new("sleep", "Dormir o PC", "\uE708"),
                new("restart", "Reiniciar", "\uE777", Confirm: true),
                new("shutdown", "Desligar", "\uE7E8", Confirm: true),
            }),
        }.Where(i => !(run.IsApp && i.Id is "suspend" or "fpsmenu")).ToList();
        var overlay = new InGameMenu(run.Card, run.IsApp, run.Started, items, 1.0, action => OnInGameChoice(action));
        overlay.Closed += (_, _) => { if (ReferenceEquals(_igOverlay, overlay)) _igOverlay = null; BoostForMenu(false); };
        _igOverlay = overlay;
        if (!run.IsApp) _ = FillMenuAchievementsAsync(overlay, run.Card); // after _igOverlay is set: a cached answer used to be dropped as "menu closed"
        UpdatePerfOverlay(); // the menu is on: the counters step aside
        var fullscreenState = WindowFront.FullscreenState();
        XboxMode.Note($"Menu sobre o jogo: estado de tela cheia do Windows = {fullscreenState} (3 = tela cheia exclusiva)");
        BoostForMenu(true);
        try { overlay.Show(); overlay.KeepOnTop(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            XboxMode.Log("Não consegui abrir o menu sobre o jogo: " + ex.Message);
            BoostForMenu(false);
            _igOverlay = null;
            await SuspendRunAsync(run, announce: false);
            OpenInGamePanel(run);
            return;
        }
        XboxMode.Log("Menu sobre o jogo aberto.");

        // As in the Scarlett launcher: the menu is shown first, and only when it is really on screen the game is frozen and muted.
        await Task.Delay(120);
        if (!ReferenceEquals(_igOverlay, overlay)) return; // closed meanwhile
        overlay.KeepOnTop();
        if (!overlay.IsVisible || WindowFront.FullscreenState() == 3)
        {
            // The overlay cannot be drawn over a game in real (exclusive) full screen (IsVisible is true even then: the window exists, the game just covers it):
            // the launcher's own panel takes its place, which is always seen.
            XboxMode.Log("O menu sobre o jogo não apareceu: usando o painel do launcher.");
            _igOverlay = null;
            overlay.Close();
            await SuspendRunAsync(run, announce: false);
            OpenInGamePanel(run);
            return;
        }
        if (!run.IsApp) await SuspendRunAsync(run, announce: false); // apps only get the menu: nothing is frozen
    }

    /// <summary>The achievements shown beside the menu: from the cache of the game page when fresh, otherwise read now (the game is paused meanwhile).</summary>
    private async Task FillMenuAchievementsAsync(InGameMenu menu, GameCard card)
    {
        AchievementSet? set = null;
        string? problem = null;
        try
        {
            if (_achCache.TryGetValue(card.Key, out var cached) && DateTime.UtcNow - cached.At < TimeSpan.FromMinutes(30)) set = cached.Set;
            else
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                var game = card.Game;
                if (game.Source == "Steam") set = await SteamAchievements.FetchAsync(LibraryService.Web, game, _profile.SteamId, Cfg.SteamWebApiKey, cts.Token);
                else if (game.Source == "Epic")
                {
                    var tokens = await _library.FreshEpicTokensAsync();
                    set = await new EpicAchievementsClient(LibraryService.Web).FetchAsync(tokens, game.CatalogNamespace, "pt-BR", cts.Token);
                }
                else if (game.Source == "Emulator") set = await XenonLauncher.Core.Emulation.RetroAchievements.FetchAsync(LibraryService.Web, game, Cfg.RetroAchievementsUser, Cfg.RetroAchievementsKey, cts.Token);
                else set = AchievementSet.Failed("source");
                if (set.Problem is null or "noprogress" or "none") _achCache[card.Key] = (DateTime.UtcNow, set);
            }
        }
        catch (Exception)
        {
            set = AchievementSet.Failed("fetch"); // whatever went wrong, the menu must not stay on "Carregando conquistas…"
        }
        set ??= AchievementSet.Failed("fetch");
        if (set.Items.Count == 0) problem = AchievementProblemText(set.Problem);
        if (!ReferenceEquals(_igOverlay, menu)) return; // the menu was closed meanwhile
        menu.SetAchievements(set, problem, (image, url) => _ = SetThumbAsync(image, url, 112));
    }

    private string FpsToggleText() => AppTexts.T("Contador de FPS") + ": " + AppTexts.T(Cfg.OverlayStyle == "off" ? "Desligado" : "Ligado");

    private string FpsFormatText() => AppTexts.T("Formato do contador") + ": " + AppTexts.T(NameOf(OverlayStyles, Cfg.OverlayStyle == "off" ? Cfg.OverlayLastStyle : Cfg.OverlayStyle));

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
            if (action is not ("restart" or "shutdown" or "fps" or "fpsformat"))
            {
                var overlay = _igOverlay;
                _igOverlay = null;
                overlay?.Close();
                InGamePanel.Visibility = Visibility.Collapsed;
            }
            switch (action)
            {
                case "resume": if (run.IsApp) await Task.Run(() => BringRunToFront(run)); else await ResumeRunAsync(run, toFront: true); break;
                case "library": case "suspend":
                    BringLauncherToFront(attachInput: run.IsApp); // a game is frozen: its input queue must not be joined
                    ShowPage(action == "suspend" ? "Home" : "Library");
                    if (!run.IsApp) Say($"{run.Card.Name} está pausado. Ele fica em Jogos abertos.");
                    break;
                case "fps":
                    if (Cfg.OverlayStyle == "off") Cfg.OverlayStyle = Cfg.OverlayLastStyle;
                    else { Cfg.OverlayLastStyle = Cfg.OverlayStyle; Cfg.OverlayStyle = "off"; }
                    App.Store.Save(Cfg);
                    _igOverlay?.SetText("fps", FpsToggleText());
                    _igOverlay?.SetText("fpsformat", FpsFormatText());
                    break;
                case "fpsformat":
                    var formats = new[] { "minimal", "row", "compact", "full" };
                    var at = Array.IndexOf(formats, Cfg.OverlayStyle == "off" ? Cfg.OverlayLastStyle : Cfg.OverlayStyle);
                    Cfg.OverlayStyle = Cfg.OverlayLastStyle = formats[(at + 1) % formats.Length];
                    App.Store.Save(Cfg);
                    _igOverlay?.SetText("fps", FpsToggleText());
                    _igOverlay?.SetText("fpsformat", FpsFormatText());
                    break;
                case "close": await StopGameAsync(run); break;
                case "kill": await ForceStopAsync(run); BringLauncherToFront(); break;
                case "sleep": _ = SleepPcAsync(); break;
                case "restart": Process.Start(new ProcessStartInfo("shutdown", "/r /t 0") { CreateNoWindow = true, UseShellExecute = false }); break;
                case "shutdown": Process.Start(new ProcessStartInfo("shutdown", "/s /t 0") { CreateNoWindow = true, UseShellExecute = false }); break;
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { Say("Não consegui executar essa ação."); }
    }
}
