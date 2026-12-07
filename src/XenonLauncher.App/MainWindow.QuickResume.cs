using System.Windows;
using System.Windows.Controls;
using XenonLauncher.Core;

namespace XenonLauncher.App;

// Quick Resume: games left open are paused (frozen, muted, memory pushed out of RAM) when the launcher comes to the front, and they
// wait on the Home in the "Jogos abertos" shelf. One click wakes the game right where it was. Modelled on Scarlett's QuickResume.
public partial class MainWindow
{
    private const ulong ReserveBytes = 10UL * 1024 * 1024 * 1024; // free commit below this: the oldest paused game is closed
    private string _shelfSig = "";

    /// <summary>Keeps the "Jogos abertos" shelf and the badges of the tiles in step with the running games.</summary>
    private void RefreshOpenShelf()
    {
        var live = _runs.Values.Where(r => !r.Stopping && (r.Running || r.Suspended)).OrderBy(r => r.Started).ToList();
        foreach (var card in _all)
        {
            var run = live.FirstOrDefault(r => r.Card.Key == card.Key);
            card.SetRunState(run is not null, run?.Suspended == true);
        }
        var sig = string.Join(",", live.Select(r => r.Card.Key));
        if (sig == _shelfSig) return;
        _shelfSig = sig;
        OpenRow.ItemsSource = live.Select(r => r.Card).ToList();
        OpenShelf.Visibility = live.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnOpenClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: GameCard card } || !_runs.TryGetValue(card.Key, out var run)) return;
        if (run.Suspended) _ = ResumeRunAsync(run, toFront: true);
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

    private void OnGameUpdatesRefreshTiles()
    {
        foreach (var card in _all) card.RefreshUpdate();
    }

    /// <summary>A new game was started: when the system is short on memory, the oldest paused game is closed (like Scarlett's MakeRoom).</summary>
    private async Task MakeRoomAsync(string startedKey)
    {
        try
        {
            await Task.Delay(4000);
            for (var i = 0; i < 4; i++)
            {
                if (await Task.Run(GameFreeze.FreeCommitBytes) >= ReserveBytes) return;
                var oldest = _runs.Values.Where(r => r.Suspended && !r.NoFreeze && r.Card.Key != startedKey).OrderBy(r => r.Started).FirstOrDefault();
                if (oldest is null) return;
                XboxMode.Note($"Pouca memória: fechando {oldest.Card.Name}");
                Say($"Pouca memória: fechei {oldest.Card.Name}, que estava pausado.");
                await StopGameAsync(oldest);
                await Task.Delay(2500);
            }
        }
        catch (Exception) { }
    }
}
