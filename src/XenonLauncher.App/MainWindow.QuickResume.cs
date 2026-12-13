using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using XenonLauncher.Core;

namespace XenonLauncher.App;

// Quick Resume: games left open are paused (frozen, muted, memory pushed out of RAM) when the launcher comes to the front, and they
// wait on the Home in the "Jogos abertos" shelf. One click wakes the game right where it was. Modelled on Scarlett's QuickResume.
public partial class MainWindow
{
    private static long ReserveBytes => (long)Math.Clamp(App.Settings.QuickResumeReserveGb, 2, 32) << 30; // free commit below this: the oldest paused game is closed
    private bool _adopted;
    private string _shelfSig = "";

    /// <summary>Keeps the "Jogos abertos" shelf and the badges of the tiles in step with the running games.</summary>
    private void RefreshOpenShelf()
    {
        var live = _runs.Values.Where(r => !r.Stopping && (r.Running || r.Suspended)).OrderBy(r => r.IsApp).ThenBy(r => r.Started).ToList();
        foreach (var card in _all)
        {
            var run = live.FirstOrDefault(r => r.Card.Key == card.Key);
            card.SetRunState(run is not null, run?.Suspended == true);
        }
        var shelf = live.Where(r => !r.IsApp).ToList(); // for now only games are in the Quick Resume line (apps are never paused)
        var sig = string.Join(",", shelf.Select(r => r.Card.Key));
        if (sig == _shelfSig) return;
        _shelfSig = sig;
        QueueHomePanels();
        var inRow = InRowPlace;
        OpenRow.ItemsSource = inRow ? null : shelf.Select(r => r.Card).ToList();
        OpenShelf.Visibility = shelf.Count > 0 && !inRow ? Visibility.Visible : Visibility.Collapsed;
        if (inRow) { _homeSig = ""; Rebuild(); } // the games take the first places of Recentes
    }

    /// <summary>The open and paused games, in the order of the shelf (used when they are shown at the start of Recentes).</summary>
    private List<GameCard> LiveCards() => _runs.Values.Where(r => !r.IsApp && !r.Stopping && (r.Running || r.Suspended)).OrderBy(r => r.Started).Select(r => r.Card).ToList();

    private void ActivateRun(GameRun run)
    {
        if (run.IsApp) _ = Task.Run(() => BringRunToFront(run));
        else if (run.Suspended) _ = ResumeRunAsync(run, toFront: true);
        else
        {
            var folder = run.Folder;
            _ = Task.Run(() =>
            {
                foreach (var p in FindProcesses(folder))
                {
                    try { if (p.MainWindowHandle != IntPtr.Zero) { var h = p.MainWindowHandle; Dispatcher.Invoke(() => WindowFront.BringToFront(h)); break; } }
                    catch (Exception) { }
                    finally { p.Dispose(); }
                }
            });
        }
    }

    // ---- Paused games survive a mode switch or a restart of the launcher -----------------------------------------------------------

    /// <summary>The window is closing: paused games stay paused (as plain suspended processes) and are listed in a file.</summary>
    private void SaveRuns()
    {
        var saved = new List<QuickResumeStore.Saved>();
        foreach (var run in _runs.Values.Where(r => r.Suspended && !r.IsApp).ToList())
        {
            var procs = GameFreeze.Persist(run.Folder);
            if (procs.Count == 0) { GameFreeze.Mute(run.Folder, false); continue; }
            saved.Add(new QuickResumeStore.Saved { Key = run.Card.Key, Folder = run.Folder, Started = run.Started, CommitBytes = run.CommitBytes, Pids = procs.Select(p => p.Pid).ToList(), Starts = procs.Select(p => p.Start).ToList() });
        }
        // games that were running (not paused) simply keep running
        QuickResumeStore.Save(saved);
    }

    /// <summary>Takes over the games an earlier window (or an earlier run of the launcher) left paused. Called when the library is known.</summary>
    private void AdoptSaved()
    {
        if (_adopted) return;
        _adopted = true;
        foreach (var entry in QuickResumeStore.TakeAlive())
        {
            var card = _all.FirstOrDefault(c => c.Key == entry.Key);
            if (card is null || _runs.ContainsKey(entry.Key)) { GameFreeze.Adopt(entry.Pids); GameFreeze.Resume(entry.Folder); GameFreeze.Mute(entry.Folder, false); continue; }
            GameFreeze.Adopt(entry.Pids);
            _runs[entry.Key] = new GameRun { Card = card, Folder = entry.Folder, Started = entry.Started, Running = true, Suspended = true, WasFront = true, CommitBytes = entry.CommitBytes, ResumedAt = DateTime.MinValue };
            XboxMode.Note($"Jogo pausado reaproveitado: {card.Name}");
        }
        if (_runs.Count > 0) { BackgroundPad.SetActive(true); _runTimer.Start(); UpdatePlayButton(); }
    }

    // ---- Sleep: the games are paused before the PC goes to sleep --------------------------------------------------------------------

    /// <summary>
    /// Sleeps the PC from any menu. First the menu over the game closes (it used to stay open: the button that woke the PC pressed "Dormir" again),
    /// the open game is paused and the launcher waits on the Home, where the paused games are in the "Jogos abertos" line.
    /// </summary>
    private DateTime _lastWake;

    private async Task SleepPcAsync()
    {
        try
        {
            var overlay = _igOverlay;
            _igOverlay = null;
            overlay?.Close();
            InGamePanel.Visibility = Visibility.Collapsed;
            foreach (var run in _runs.Values.Where(r => !r.IsApp && r.Running && !r.Suspended && !r.Stopping && !App.Settings.NoSuspend.Contains(r.Card.Key)).ToList())
                await SuspendRunAsync(run, announce: false);
            BringLauncherToFront(attachInput: false);
            ShowPage("Home");
            await Task.Delay(700); // lets the menu disappear and the pause finish
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { XboxMode.Log("Preparar o sono falhou: " + ex.Message); }
        _ = Task.Run(() => SetSuspendState(false, false, false)); // never on the interface thread: OnPowerMode needs it while the PC goes to sleep
    }

    private void OnPowerMode(object? sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode == Microsoft.Win32.PowerModes.Resume)
        {
            // waking up always lands on the Home of the launcher; the games that were open wait there, paused
            _lastWake = DateTime.UtcNow;
            XboxMode.Note("O PC acordou.");
            _ = Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    var menu = _igOverlay;
                    _igOverlay = null;
                    menu?.Close();
                    CloseInGameMenu(resume: false);
                    BringLauncherToFront(attachInput: false);
                    ShowPage("Home");
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                _ = ThawForAudioAsync();
            }));
            return;
        }
        if (e.Mode != Microsoft.Win32.PowerModes.Suspend || !App.Settings.SleepFreeze) return;
        List<GameRun> todo = new();
        try { Dispatcher.Invoke(() => todo = _runs.Values.Where(r => !r.IsApp && !r.Suspended && !r.Stopping && r.Running && !App.Settings.NoSuspend.Contains(r.Card.Key)).ToList(), System.Windows.Threading.DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromSeconds(3)); } // a timeout so the sleep never waits for a busy interface thread
        catch (Exception) { return; }
        foreach (var run in todo)
        {
            try
            {
                XboxMode.Note($"O PC vai dormir: pausando {run.Card.Name}");
                GameFreeze.Mute(run.Folder, true);
                if (GameFreeze.IsBlocked(run.Folder)) { run.NoFreeze = true; continue; }
                run.CommitBytes = GameFreeze.CommitOf(run.Folder);
                GameFreeze.Suspend(run.Folder);
                GameFreeze.Trim(run.Folder);
            }
            catch (Exception) { }
        }
        Dispatcher.BeginInvoke(new Action(() => { foreach (var r in todo) r.Suspended = true; UpdatePlayButton(); }));
    }

    private string? _closeArmedKey;
    private DateTime _closeArmedAt;

    /// <summary>The open or paused game under the focus on the Home (shelf or Recentes), if any.</summary>
    private GameRun? FocusedLiveRun() =>
        _page == "Home" && _detail is null && _panel is null && Keyboard.FocusedElement is FrameworkElement { DataContext: GameCard card }
        && _runs.TryGetValue(card.Key, out var run) && !run.Stopping && (run.Running || run.Suspended) ? run : null;

    /// <summary>Y on a game that is open and not paused: it is frozen and muted as when the launcher comes in front, and stays in Quick Resume.</summary>
    private async Task PauseLiveRunAsync(GameRun run)
    {
        await SuspendRunAsync(run);
        ShowHints();
    }

    /// <summary>X on an open game: the first press asks, the second (within 4 s) closes it.</summary>
    private void CloseLiveRun(GameRun run)
    {
        var key = run.Card.Key;
        if (_closeArmedKey != key || DateTime.UtcNow - _closeArmedAt > TimeSpan.FromSeconds(4))
        {
            _closeArmedKey = key;
            _closeArmedAt = DateTime.UtcNow;
            Say($"Aperte X de novo para fechar {run.Card.Name}.");
            return;
        }
        _closeArmedKey = null;
        _ = CloseLiveRunAsync(run);
    }

    private async Task CloseLiveRunAsync(GameRun run)
    {
        if (await StopGameAsync(run)) Say($"{run.Card.Name} foi fechado.");
        RefreshOpenShelf();
        RefocusSoon();
    }

    private void OnOpenClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: GameCard card } || !_runs.TryGetValue(card.Key, out var run)) return;
        ActivateRun(run);
    }

    private void OnGameUpdatesRefreshTiles()
    {
        foreach (var card in _all) card.RefreshUpdate();
    }

    /// <summary>
    /// A new game was started: keep enough memory free for it. Paused games keep what they hold, so only when the memory the system can
    /// still promise (RAM + the page file as far as it may grow) falls under the reserve are the oldest paused games closed, one by one,
    /// counting what each gives back (like Scarlett's MakeRoom). Otherwise any number of games stay paused.
    /// </summary>
    private async Task MakeRoomAsync(string startedKey)
    {
        try
        {
            await Task.Delay(600);
            var free = await Task.Run(GameFreeze.FreeCommitBytes);
            var paused = _runs.Values.Where(r => r.Suspended && !r.NoFreeze && r.Card.Key != startedKey).OrderBy(r => r.Started).ToList();
            XboxMode.Note($"Antes de abrir: {free / 1048576} MB livres para prometer, {paused.Count} jogo(s) pausado(s)");
            foreach (var oldest in paused)
            {
                if (free >= ReserveBytes) break;
                XboxMode.Note($"Pouca memória: fechando {oldest.Card.Name} ({oldest.CommitBytes / 1048576} MB)");
                Say($"Pouca memória: fechando {oldest.Card.Name}, que estava pausado. Ele tem tempo para salvar.");
                if (await CloseForRoomAsync(oldest)) free += oldest.CommitBytes;
            }
        }
        catch (Exception) { }
    }

    /// <summary>
    /// Closes a paused game to make room, giving it time to save: it is woken, asked to close like the X of its window, and waited for up
    /// to 20 s. A game that does not close in time is NOT killed: it goes back to Quick Resume. Returns true when it is gone.
    /// </summary>
    private async Task<bool> CloseForRoomAsync(GameRun run)
    {
        if (run.Stopping) return false;
        var folder = run.Folder;
        await ResumeRunAsync(run, toFront: false);
        run.Stopping = true;
        UpdatePlayButton();
        var gone = false;
        try
        {
            gone = await Task.Run(() =>
            {
                GameFreeze.Mute(folder, true); // woken only to close: no sound
                var processes = FindProcesses(folder);
                foreach (var p in processes) { try { p.CloseMainWindow(); } catch { } p.Dispose(); }
                for (var i = 0; i < 80; i++) // 20 s
                {
                    if (!StillRunning(folder)) return true;
                    Thread.Sleep(250);
                }
                return false;
            });
        }
        catch (Exception) { }
        run.Stopping = false;
        if (gone) { UpdatePlayButton(); return true; }
        await SuspendRunAsync(run, announce: false); // back where it was
        Say($"{run.Card.Name} não fechou a tempo e continua em Jogos abertos.");
        return false;
    }

    /// <summary>
    /// The PC woke up with paused games. Windows rebuilds the sound devices on a wake, and a frozen game cannot answer that: the whole system
    /// stayed without sound until the game was closed. So each paused game is thawed (muted) for a few seconds, so it can take part in the
    /// reset, and frozen again.
    /// </summary>
    private async Task ThawForAudioAsync()
    {
        var todo = _runs.Values.Where(r => !r.IsApp && r.Suspended && !r.NoFreeze && !r.Stopping && !r.Refreezing).ToList();
        var muteOnly = _runs.Values.Where(r => !r.IsApp && r.Suspended && r.NoFreeze).ToList();
        if (todo.Count == 0 && muteOnly.Count == 0) return;
        XboxMode.Note($"O PC acordou: descongelando {todo.Count} jogo(s) por alguns segundos para o som se refazer.");
        foreach (var run in todo) run.Refreezing = true;
        try
        {
            await Task.Run(async () =>
            {
                foreach (var run in todo) { try { GameFreeze.Resume(run.Folder); GameFreeze.Mute(run.Folder, true); } catch (Exception) { } }
                // A game woken by the user sees the network and the controller come back while it runs. Frozen, it would see it all at once
                // when it is resumed (and some games, like Scarlett's Haste and Silksong cases, then crash or give up). So it stays awake (muted)
                // until the network is back (up to 25 s) plus a settling time, and only then is frozen again.
                var network = await WaitForNetworkAsync(TimeSpan.FromSeconds(25));
                XboxMode.Note(network ? "O PC acordou: rede de volta." : "O PC acordou: a rede não voltou em 25 s.");
                for (var i = 0; i < 12; i++) // 6 s of settling (the sound devices come back; a session created meanwhile starts unmuted, so the mute is repeated)
                {
                    await Task.Delay(500);
                    foreach (var run in todo.Concat(muteOnly)) { try { GameFreeze.Mute(run.Folder, true); } catch (Exception) { } }
                }
                foreach (var run in todo)
                {
                    try
                    {
                        if (!run.Suspended || run.Stopping) continue; // it was resumed or closed in the meantime
                        XboxMode.Note($"{run.Card.Name} acordado: {GameFreeze.Describe(run.Folder)}");
                        run.Pids = GameFreeze.PidsOf(run.Folder);
                        if (!GameFreeze.Suspend(run.Folder)) { run.NoFreeze = true; continue; }
                        GameFreeze.Trim(run.Folder);
                        XboxMode.Note($"{run.Card.Name} pausado de novo: {GameFreeze.Describe(run.Folder)}");
                    }
                    catch (Exception) { }
                }
            });
        }
        finally { foreach (var run in todo) run.Refreezing = false; }
        XboxMode.Note("Jogos pausados de novo depois do sono.");
    }

    /// <summary>True when a network connection is up (it can take a few seconds after a wake); false when it did not come back in time.</summary>
    private static async Task<bool> WaitForNetworkAsync(TimeSpan limit)
    {
        var until = DateTime.UtcNow + limit;
        while (DateTime.UtcNow < until)
        {
            try { if (System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable()) { await Task.Delay(1500); return true; } } catch (Exception) { }
            await Task.Delay(500);
        }
        return false;
    }
}
