using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using XenonLauncher.Core;

namespace XenonLauncher.App;

// The green button on the game page follows the game: Jogar -> Iniciando… (just pressed) -> Parar (the game is open).
// Parar closes the game. "Open" means a process running from the game's own folder.
public partial class MainWindow
{
    private sealed class GameRun
    {
        public required GameCard Card;
        public required string Folder;
        public DateTime Started = DateTime.UtcNow;
        public bool Running;
        public int Misses;
        public bool Stopping;
        public bool Suspended;   // frozen and muted: the launcher (or the in-game menu) is in front
        public bool IsApp;       // an app opened from the launcher: listed and closable from the menu, never paused
        public bool Explorer;    // File Explorer: its windows (class CabinetWClass), since explorer.exe is also the desktop
        public string? Exe;      // the app's executable
        public long CommitBytes; // memory the game holds while paused
        public List<int> Pids = new(); // its processes when it was last paused (to log how they ended)
        public bool NoFreeze;    // anti-cheat: only muted
        public bool WasFront;    // the game had the screen at least once
        public int Rescues;      // times its window was brought to the front while it started (it hid, was minimized, or is a launcher waiting for Play)
        public DateTime LastRescue = DateTime.MinValue;
        public DateTime ResumedAt = DateTime.MinValue;
        public bool Refreezing;  // after the PC woke: thawed for a few seconds so the sound stack can settle, then frozen again
    }

    private readonly Dictionary<string, GameRun> _runs = new();
    private readonly DispatcherTimer _runTimer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private bool _runBusy;

    private void InitRunWatch() => _runTimer.Tick += async (_, _) => await PollRunsAsync();

    /// <summary>Called right after a game was started.</summary>
    private void TrackRun(GameCard card)
    {
        var folder = ProcessScope.Resolve(card.Game);
        if (folder is null) return; // without its folder the launcher cannot tell when the game is open: the button stays "Jogar"
        _runs[card.Key] = new GameRun { Card = card, Folder = folder };
        _ = MakeRoomAsync(card.Key);
        UpdateTopmost(raise: false); // a game is starting: the launcher must not stay above it
        UpdatePlayButton();
        BackgroundPad.SetActive(true);
        _runTimer.Start();
    }

    private void UpdatePlayButton()
    {
        RefreshOpenShelf();
        if (_detail is not { } card) return;
        DetailPlay.Content = _runs.TryGetValue(card.Key, out var run)
            ? (run.Stopping ? "Parando…" : run.Suspended ? "Continuar" : run.Running ? "Parar" : DateTime.UtcNow - run.Started > TimeSpan.FromSeconds(8) ? "Forçar fechamento" : "Iniciando…")
            : card.Game.NotInstalled ? "Instalar" : "Jogar";
    }

    private bool _background;

    /// <summary>Hands back what the launcher no longer needs: a full, compacting collection (the big decoded pictures live in the large object heap) and the working set.</summary>
    private static void TrimMemory()
    {
        try
        {
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            SetProcessWorkingSetSize(System.Diagnostics.Process.GetCurrentProcess().Handle, new IntPtr(-1), new IntPtr(-1));
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);

    /// <summary>
    /// A game is in front and the launcher only waits behind it: it gives the game the machine. Lower process priority, the controller read half as
    /// often, no clock tick (nothing is seen), the memory it does not need handed back to Windows, and the look-up of the games rarer.
    /// Everything is undone the moment the launcher is in front (or its menu opens) again.
    /// </summary>
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern int D3DKMTSetProcessSchedulingPriorityClass(IntPtr process, int priority);
    private bool _menuBoost;
    private int _gpuClass = 3; // D3DKMT_SCHEDULINGPRIORITYCLASS_NORMAL

    /// <summary>
    /// While the menu is open beside the game the launcher is what the person is looking at, and the game (frozen, but still holding the graphics card)
    /// must not make its animations stutter: above-normal CPU priority and above-normal priority in the graphics scheduler. Back to normal on close.
    /// </summary>
    private void BoostForMenu(bool on)
    {
        if (_menuBoost == on) return;
        _menuBoost = on;
        ApplyPriority();
    }

    private void ApplyPriority()
    {
        var process = System.Diagnostics.Process.GetCurrentProcess();
        try { process.PriorityClass = _menuBoost ? System.Diagnostics.ProcessPriorityClass.AboveNormal : _background ? System.Diagnostics.ProcessPriorityClass.BelowNormal : System.Diagnostics.ProcessPriorityClass.Normal; }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        var gpu = _menuBoost ? 4 : 3; // 4 = above normal (does not need administrator rights; the higher ones do)
        if (gpu == _gpuClass) return;
        try
        {
            var status = D3DKMTSetProcessSchedulingPriorityClass(process.Handle, gpu);
            if (status == 0) _gpuClass = gpu;
            XboxMode.Note($"Prioridade da placa de vídeo: classe {gpu}, retorno {status:X}");
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or System.ComponentModel.Win32Exception) { }
    }

    private void SetBackgroundMode(bool on)
    {
        if (_background == on) return;
        _background = on;
        ApplyPriority();
        _pad.SetBackground(on);
        if (on)
        {
            _clock.Stop();
            XboxMode.Note("Jogo na frente: o launcher fica em segundo plano (prioridade baixa, leitura do controle mais lenta).");
            _ = Task.Delay(4000).ContinueWith(_ =>
            {
                if (_background) SetProcessWorkingSetSize(System.Diagnostics.Process.GetCurrentProcess().Handle, new IntPtr(-1), new IntPtr(-1));
            }, TaskScheduler.Default);
        }
        else
        {
            UpdateClock();
            _clock.Start();
        }
    }

    private async Task PollRunsAsync()
    {
        if (_runBusy) return;
        _runBusy = true;
        try
        {
            var snapshot = _runs.Values.ToList();
            if (snapshot.Count == 0) { SetBackgroundMode(false); BackgroundPad.SetActive(XboxMode.Active); _runTimer.Stop(); return; }
            var open = await Task.Run(() => AreRunsOpen(snapshot));
            var (frontPid, frontPath) = await Task.Run(ForegroundProcess);
            var frontWindow = GetForegroundWindow();
            var launcherFront = frontPid == Environment.ProcessId;

            var backToLauncher = false;
            foreach (var run in snapshot)
            {
                if (!_runs.ContainsKey(run.Card.Key)) continue;
                var found = open.TryGetValue(run.Card.Key, out var isOpen) && isOpen;
                if (found)
                {
                    run.Misses = 0; run.Running = true;
                    var gameFront = IsRunInFront(run, frontPath, frontWindow);
                    if (gameFront) run.WasFront = true;
                    // Starting and the launcher still has the screen: the window of the game may be minimized (some games do it while they switch to full
                    // screen) or be a launcher of the game waiting for Play behind us. Bring it to the front, a few times at most.
                    else if (launcherFront && !run.WasFront && !run.IsApp && !run.Suspended && run.Rescues < 3
                        && DateTime.UtcNow - run.Started is var since && since > TimeSpan.FromSeconds(4) && since < TimeSpan.FromSeconds(90)
                        && DateTime.UtcNow - run.LastRescue > TimeSpan.FromSeconds(6))
                    {
                        run.LastRescue = DateTime.UtcNow;
                        _ = RescueStartingGameAsync(run);
                    }
                    // The launcher came to the front while the game was running (Home, Alt+Tab, the shell): the game is paused and muted.
                    else if (launcherFront && run.WasFront && Cfg.QuickResume && !run.Suspended && !run.IsApp && !run.Stopping && DateTime.UtcNow - run.ResumedAt > TimeSpan.FromSeconds(6)) _ = SuspendRunAsync(run);
                    continue;
                }
                if (run.Running)
                {
                    if (++run.Misses >= 2)
                    {
                        _runs.Remove(run.Card.Key); // the game (or app) closed
                        var wake = _lastWake == default ? "nunca" : $"{(DateTime.UtcNow - _lastWake).TotalMinutes:0} min atrás";
                        var resumed = run.ResumedAt == DateTime.MinValue ? "nunca" : $"{(DateTime.UtcNow - run.ResumedAt).TotalMinutes:0} min";
                        XboxMode.Note($"{run.Card.Name} fechou (suspenso={run.Suspended}, aberto há {(DateTime.UtcNow - run.Started).TotalMinutes:0} min, retomado: {resumed}, o PC acordou: {wake}) — {GameFreeze.ExitInfo(run.Pids)}");
                        if (!run.IsApp) { PlayLog.Finish(run.Card, run.Started); backToLauncher = true; }
                    }
                }
                else if (DateTime.UtcNow - run.Started > TimeSpan.FromSeconds(45)) // it never opened: close what is left of it
                {
                    // ...unless another program has the screen: a launcher the game handed over to (outside the game's folder) can take minutes to start it
                    if (!launcherFront && !run.IsApp && DateTime.UtcNow - run.Started < TimeSpan.FromMinutes(5)) continue;
                    _runs.Remove(run.Card.Key);
                    if (run.IsApp) continue; // an app that did not show up as a process (it was already open, or hands over to another): nothing to close
                    var leftover = run.Folder;
                    _ = Task.Run(() => KillAll(leftover));
                    Say($"{run.Card.Name} não abriu. Encerrei o que ficou travado.");
                }
            }
            var inFront = _runs.Values.Where(r => r.Running && !r.Suspended && IsRunInFront(r, frontPath, frontWindow)).ToList();
            _gameInFront = inFront.Count > 0;
            _frontRun = inFront.OrderBy(r => r.IsApp).FirstOrDefault(); // a game wins over a launcher of games such as Steam
            UpdatePerfOverlay();
            SetBackgroundMode(_gameInFront && !launcherFront && _igOverlay is null && !InGameOpen);
            BackgroundPad.SetActive(_runs.Count > 0 || XboxMode.Active); // the controller is read in the background while a game is open
            UpdatePlayButton();
            if (_runs.Count == 0) _runTimer.Stop();
            // every game paused and the launcher in front: nothing changes quickly, so the look-up is rarer (it enumerates every process)
            var calm = TimeSpan.FromSeconds(_runs.Count > 0 && launcherFront && _runs.Values.All(r => r.Suspended) ? 5 : _background ? 3 : 1.5);
            if (_runTimer.Interval != calm) _runTimer.Interval = calm;
            if (backToLauncher) { BringLauncherToFront(); _ = RefreshAsync(); } // new last-played and play time
        }
        catch { /* the next poll tries again */ }
        finally { _runBusy = false; }
    }

    /// <summary>A game that is starting has a window but the launcher still has the screen: restore it if it is minimized and bring it to the front.</summary>
    private async Task RescueStartingGameAsync(GameRun run)
    {
        var folder = run.Folder;
        var window = await Task.Run(() =>
        {
            var found = IntPtr.Zero;
            var list = FindProcesses(folder);
            foreach (var p in list) { try { if (found == IntPtr.Zero && p.MainWindowHandle != IntPtr.Zero) found = p.MainWindowHandle; } catch (Exception) { } }
            foreach (var p in list) p.Dispose();
            return found;
        });
        if (window == IntPtr.Zero || !_runs.ContainsKey(run.Card.Key) || run.WasFront || run.Suspended) return;
        run.Rescues++;
        XboxMode.Note($"{run.Card.Name}: a janela do jogo não está na frente durante a inicialização; trazendo ({run.Rescues}/3).");
        WindowFront.BringToFront(window); // also restores it when it is minimized
    }

    /// <summary>Freezes and mutes the game (the launcher or the in-game menu is in front).</summary>
    private async Task SuspendRunAsync(GameRun run, bool announce = true)
    {
        if (run.Suspended) return;
        run.Suspended = true;
        _gameInFront = false;
        var folder = run.Folder;
        var firstTime = !run.NoFreeze;
        var noSuspend = Cfg.NoSuspend.Contains(run.Card.Key); // the user turned Quick Resume off for this game: it is only muted
        XboxMode.Note($"Pausando {run.Card.Name}…");
        var work = Task.Run(() =>
        {
            GameFreeze.Mute(folder, true); // silence first: a frozen game cannot answer the audio service
            XboxMode.Note("Pausa: som cortado.");
            if (GameFreeze.IsBlocked(folder) || noSuspend) { run.NoFreeze = true; return; }
            run.CommitBytes = GameFreeze.CommitOf(folder);
            run.Pids = GameFreeze.PidsOf(folder);
            if (!GameFreeze.Suspend(folder)) { run.NoFreeze = true; return; } // the window's process would not freeze: nothing stays half-frozen
            XboxMode.Note("Pausa: processos congelados — " + GameFreeze.Describe(folder));
            GameFreeze.Trim(folder);
            XboxMode.Note("Pausa: memória liberada.");
        });
        try { await work.WaitAsync(TimeSpan.FromSeconds(8)); }
        catch (TimeoutException) { XboxMode.Note("Pausa: demorou mais de 8 s, seguindo sem esperar."); }
        UpdatePlayButton();
        if (run.NoFreeze) { if (firstTime) Say($"{run.Card.Name} não pode ser pausado (anti-cheat ou desligado nas opções do jogo): só silenciei."); }
        else if (announce) Say($"{run.Card.Name} está pausado. Aperte Continuar para voltar.");
    }

    /// <summary>Unfreezes and unmutes the game; with <paramref name="toFront"/> its window gets the screen back.</summary>
    private async Task ResumeRunAsync(GameRun run, bool toFront)
    {
        var folder = run.Folder;
        for (var i = 0; run.Refreezing && i < 60; i++) await Task.Delay(150); // the wake-up thaw is under way: wait for it to end
        XboxMode.Note($"Continuando {run.Card.Name}…");
        run.Suspended = false;
        run.ResumedAt = DateTime.UtcNow;
        await Task.Run(() =>
        {
            GameFreeze.Resume(folder);
            GameFreeze.Mute(folder, false);
            XboxMode.Note("Retomado: " + GameFreeze.Describe(folder));
            if (!toFront) return;
            // wait (up to 10 s: its memory comes back from the page file first) for the woken game's window to answer, then give it the screen
            for (var i = 0; i < 50; i++)
            {
                IntPtr window = IntPtr.Zero;
                foreach (var p in FindProcesses(folder))
                {
                    try { if (window == IntPtr.Zero && p.MainWindowHandle != IntPtr.Zero && p.Responding) window = p.MainWindowHandle; }
                    catch (Exception) { }
                    finally { p.Dispose(); }
                }
                if (window != IntPtr.Zero) { var handle = window; Dispatcher.Invoke(() => WindowFront.BringToFront(handle)); break; }
                Thread.Sleep(200);
            }
        });
        UpdateTopmost(raise: false);
        UpdatePlayButton();
    }

    private bool _gameInFront;

    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);

    private static (int Pid, string? Path) ForegroundProcess()
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero) return (0, null);
        GetWindowThreadProcessId(window, out var pid);
        return ((int)pid, ImagePath((int)pid));
    }

    /// <summary>Gives every paused game back its sound and its life (the launcher is closing).</summary>
    private void ReleasePausedGames()
    {
        foreach (var run in _runs.Values.Where(r => r.Suspended).ToList())
        {
            GameFreeze.Resume(run.Folder);
            GameFreeze.Mute(run.Folder, false);
            run.Suspended = false;
        }
    }

    /// <summary>A game was closed: the launcher comes back in front.</summary>
    private void BringLauncherToFront(bool attachInput = true)
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Topmost = true; // above whatever is left on screen even if Windows is slow to hand over the focus
        Topmost = false;
        Activate();
        WindowFront.BringToFront(new WindowInteropHelper(this).Handle, attachInput);
        RefreshWindowBounds();
        // the game may still be handing the screen back (resolution change): fix the window once more a moment later
        var later = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
        later.Tick += (_, _) => { later.Stop(); RefreshWindowBounds(); ApplyScale(); FitTiles(); EnsureFocus(); };
        later.Start();
        Dispatcher.BeginInvoke(new Action(EnsureFocus), DispatcherPriority.Loaded);
    }

    /// <summary>Closes without asking every process of the game's folder (a game that froze while starting does not answer a polite close).</summary>
    internal static void KillAll(string folder)
    {
        var processes = FindProcesses(folder);
        foreach (var p in processes) { try { p.Kill(entireProcessTree: true); } catch { } }
        foreach (var p in processes) { try { p.WaitForExit(2000); } catch { } p.Dispose(); }
    }

    /// <summary>"Iniciando…" pressed again: the game did not open, so it is force-closed and the button goes back to Jogar.</summary>
    private async Task ForceStopAsync(GameRun run)
    {
        if (run.Stopping) return;
        var wasSuspended = run.Suspended;
        if (run.Suspended) await ResumeRunAsync(run, toFront: false); // its mute must not outlive it
        run.Stopping = true;
        UpdatePlayButton();
        var folder = run.Folder;
        if (run.IsApp) await Task.Run(() => CloseApp(run, force: true)); else
        await Task.Run(() => KillAll(folder));
        if (!run.IsApp && await Task.Run(() => StillRunning(folder)))
        {
            // Windows did not let the launcher close it: the game stays where it was (in Quick Resume if it was paused there)
            run.Stopping = false;
            if (wasSuspended) await SuspendRunAsync(run, announce: false);
            UpdatePlayButton();
            Say($"O Windows não deixou fechar {run.Card.Name}. Ele continua em Jogos abertos.");
            return;
        }
        _runs.Remove(run.Card.Key);
        UpdateTopmost(raise: false);
        UpdatePlayButton();
        Say($"{run.Card.Name} foi fechado à força.");
    }

    private static bool StillRunning(string folder)
    {
        var left = FindProcesses(folder);
        var any = left.Count > 0;
        foreach (var p in left) p.Dispose();
        return any;
    }

    /// <summary>Closes the game politely (then by force after 3 s). Returns false when it is still there (Windows would not close it); a game that was paused goes back to Quick Resume.</summary>
    private async Task<bool> StopGameAsync(GameRun run)
    {
        if (run.Stopping) return false;
        var wasSuspended = run.Suspended;
        if (run.Suspended) await ResumeRunAsync(run, toFront: false); // a frozen game cannot answer a polite close
        run.Stopping = true;
        UpdatePlayButton();
        try
        {
            if (run.IsApp) { await Task.Run(() => CloseApp(run)); run.Stopping = false; UpdatePlayButton(); return true; }
            await Task.Run(() =>
            {
                var processes = FindProcesses(run.Folder);
                foreach (var p in processes) { try { p.CloseMainWindow(); } catch { } }
                foreach (var p in processes) { try { if (!p.WaitForExit(3000)) p.Kill(entireProcessTree: true); } catch { } }
                foreach (var p in processes) p.Dispose();
            });
            if (await Task.Run(() => StillRunning(run.Folder)))
            {
                run.Stopping = false;
                if (wasSuspended) await SuspendRunAsync(run, announce: false);
                UpdatePlayButton();
                Say($"O Windows não deixou fechar {run.Card.Name}. Ele continua em Jogos abertos.");
                return false;
            }
        }
        catch { Say($"Não consegui fechar {run.Card.Name}."); }
        run.Stopping = false;
        UpdatePlayButton();
        return true;
    }

    // ---- Finding the game's processes ---------------------------------------------------------------------------------

    [DllImport("psapi.dll")] private static extern bool EnumProcesses([Out] int[] processIds, int size, out int needed);
    private static readonly Dictionary<int, string?> PathCache = new();

    /// <summary>The image path of every process, read once per look-up (paths are remembered by process id).</summary>
    private static List<string> AllProcessPaths()
    {
        var ids = new int[4096];
        if (!EnumProcesses(ids, ids.Length * sizeof(int), out var bytes)) return new List<string>();
        var count = Math.Min(ids.Length, bytes / sizeof(int));
        var self = Environment.ProcessId;
        var result = new List<string>(count);
        lock (PathCache)
        {
            var alive = new HashSet<int>();
            for (var i = 0; i < count; i++)
            {
                var pid = ids[i];
                if (pid <= 4 || pid == self) continue;
                alive.Add(pid);
                if (!PathCache.TryGetValue(pid, out var path)) PathCache[pid] = path = ImagePath(pid);
                if (path is not null) result.Add(path);
            }
            foreach (var gone in PathCache.Keys.Where(k => !alive.Contains(k)).ToList()) PathCache.Remove(gone);
        }
        return result;
    }

    /// <summary>Which of the runs still have a process: the process list is read once for all of them.</summary>
    internal static Dictionary<string, bool> FoldersOpen(List<string> folders)
    {
        var paths = AllProcessPaths();
        return folders.ToDictionary(f => f, f => paths.Any(p => ProcessScope.IsInside(f, p)));
    }

    private static Dictionary<string, bool> AreRunsOpen(List<GameRun> runs)
    {
        var paths = AllProcessPaths();
        var result = new Dictionary<string, bool>();
        foreach (var run in runs)
        {
            result[run.Card.Key] = !run.IsApp ? paths.Any(p => ProcessScope.IsInside(run.Folder, p))
                : run.Explorer ? ExplorerWindows().Count > 0
                : paths.Any(p => string.Equals(p, run.Exe, StringComparison.OrdinalIgnoreCase));
        }
        return result;
    }

    internal static List<Process> FindProcesses(string folder)
    {
        var result = new List<Process>();
        var self = Environment.ProcessId;
        foreach (var p in Process.GetProcesses())
        {
            var keep = false;
            try
            {
                if (p.Id != self && ImagePath(p.Id) is { } path && ProcessScope.IsInside(folder, path)) keep = true;
            }
            catch { }
            if (keep) result.Add(p); else p.Dispose();
        }
        return result;
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

    private static string? ImagePath(int pid)
    {
        var handle = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if (handle == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            var size = sb.Capacity;
            return QueryFullProcessImageName(handle, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally { CloseHandle(handle); }
    }
}
