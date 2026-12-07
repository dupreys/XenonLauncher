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
        UpdateTopmost(raise: false); // a game is starting: the launcher must not stay above it
        UpdatePlayButton();
        _runTimer.Start();
    }

    private void UpdatePlayButton()
    {
        if (_detail is not { } card) return;
        DetailPlay.Content = _runs.TryGetValue(card.Key, out var run)
            ? (run.Stopping ? "Parando…" : run.Running ? "Parar" : DateTime.UtcNow - run.Started > TimeSpan.FromSeconds(8) ? "Forçar fechamento" : "Iniciando…")
            : card.Game.NotInstalled ? "Instalar" : "Jogar";
    }

    private async Task PollRunsAsync()
    {
        if (_runBusy) return;
        _runBusy = true;
        try
        {
            var snapshot = _runs.Values.ToList();
            if (snapshot.Count == 0) { _runTimer.Stop(); return; }
            var folders = snapshot.Select(r => r.Folder).Distinct().ToList();
            var open = await Task.Run(() => folders.ToDictionary(f => f, f => FindProcesses(f).Count > 0));

            var backToLauncher = false;
            foreach (var run in snapshot)
            {
                if (!_runs.ContainsKey(run.Card.Key)) continue;
                var found = open[run.Folder];
                if (found) { run.Misses = 0; run.Running = true; continue; }
                if (run.Running)
                {
                    if (++run.Misses >= 2) { _runs.Remove(run.Card.Key); PlayLog.Finish(run.Card, run.Started); backToLauncher = true; } // the game closed
                }
                else if (DateTime.UtcNow - run.Started > TimeSpan.FromSeconds(45)) // it never opened: close what is left of it
                {
                    _runs.Remove(run.Card.Key);
                    var leftover = run.Folder;
                    _ = Task.Run(() => KillAll(leftover));
                    Say($"{run.Card.Name} não abriu. Encerrei o que ficou travado.");
                }
            }
            UpdatePlayButton();
            if (_runs.Count == 0) _runTimer.Stop();
            if (backToLauncher) { BringLauncherToFront(); _ = RefreshAsync(); } // new last-played and play time
        }
        catch { /* the next poll tries again */ }
        finally { _runBusy = false; }
    }

    /// <summary>A game was closed: the launcher comes back in front.</summary>
    private void BringLauncherToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Topmost = true; // above whatever is left on screen even if Windows is slow to hand over the focus
        Topmost = false;
        Activate();
        WindowFront.BringToFront(new WindowInteropHelper(this).Handle);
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
        run.Stopping = true;
        UpdatePlayButton();
        var folder = run.Folder;
        await Task.Run(() => KillAll(folder));
        _runs.Remove(run.Card.Key);
        UpdateTopmost(raise: false);
        UpdatePlayButton();
        Say($"{run.Card.Name} foi fechado à força.");
    }

    private async Task StopGameAsync(GameRun run)
    {
        if (run.Stopping) return;
        run.Stopping = true;
        UpdatePlayButton();
        try
        {
            await Task.Run(() =>
            {
                var processes = FindProcesses(run.Folder);
                foreach (var p in processes) { try { p.CloseMainWindow(); } catch { } }
                foreach (var p in processes) { try { if (!p.WaitForExit(3000)) p.Kill(entireProcessTree: true); } catch { } }
                foreach (var p in processes) p.Dispose();
            });
        }
        catch { Say($"Não consegui fechar {run.Card.Name}."); }
        run.Stopping = false;
        UpdatePlayButton();
    }

    // ---- Finding the game's processes ---------------------------------------------------------------------------------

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
