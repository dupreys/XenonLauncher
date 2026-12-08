using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using XenonLauncher.Core;

namespace XenonLauncher.App;

// Apps opened from the launcher (Steam, File Explorer, a browser...) are listed in "Jogos abertos" next to the games and can be
// brought to the front or closed from the in-game menu. They are never frozen or muted: Quick Resume is for games only.
public partial class MainWindow
{
    private GameRun? _frontRun;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr window, StringBuilder name, int max);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr param);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    private delegate bool EnumWindowsProc(IntPtr window, IntPtr param);
    private const uint WmClose = 0x0010;

    private static string ClassOf(IntPtr window)
    {
        var sb = new StringBuilder(64);
        return window == IntPtr.Zero ? "" : sb.ToString(0, Math.Max(0, GetClassNameW(window, sb, sb.Capacity)));
    }

    private static List<IntPtr> ExplorerWindows()
    {
        var list = new List<IntPtr>();
        EnumWindows((w, _) => { if (IsWindowVisible(w) && ClassOf(w) == "CabinetWClass") list.Add(w); return true; }, IntPtr.Zero);
        return list;
    }

    private static bool IsRunOpen(GameRun run)
    {
        if (!run.IsApp) return FindProcesses(run.Folder).Count > 0;
        if (run.Explorer) return ExplorerWindows().Count > 0;
        var found = false;
        foreach (var p in Process.GetProcesses())
        {
            try { if (!found && ImagePath(p.Id) is { } path && string.Equals(path, run.Exe, StringComparison.OrdinalIgnoreCase)) found = true; }
            catch (Exception) { }
            finally { p.Dispose(); }
        }
        return found;
    }

    private static bool IsRunInFront(GameRun run, string? frontPath, IntPtr frontWindow)
    {
        if (!run.IsApp) return frontPath is not null && ProcessScope.IsInside(run.Folder, frontPath);
        if (run.Explorer) return ClassOf(frontWindow) == "CabinetWClass";
        return frontPath is not null && string.Equals(frontPath, run.Exe, StringComparison.OrdinalIgnoreCase);
    }

    private void TrackApp(AppEntry entry)
    {
        var explorer = entry.Path is { } p0 && (Path.GetFileName(p0).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) || Directory.Exists(p0))
                       || entry.Uri is { } u && u.StartsWith("shell:", StringComparison.OrdinalIgnoreCase);
        if (!explorer && (entry.Path is null || !entry.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(entry.Path))) return; // Store apps and links are not tracked
        var id = explorer ? "explorer" : entry.Path!;
        var key = GameSorter.Key(new Game("App", id, entry.Name));
        if (_runs.ContainsKey(key)) { var existing = _runs[key]; _ = Task.Run(() => BringRunToFront(existing)); return; }
        var card = new GameCard(new Game("App", id, entry.Name));
        card.SetRunState(true, false);
        var iconKey = entry.Path is not null ? "file:" + entry.Path : "";
        if (_appIcons.TryGetValue(iconKey, out var icon) && icon is not null) card.SetCover(icon);
        _runs[key] = new GameRun { Card = card, Folder = "", IsApp = true, Explorer = explorer, Exe = explorer ? null : entry.Path };
        UpdateTopmost(raise: false);
        BackgroundPad.SetActive(true);
        _runTimer.Start();
        RefreshOpenShelf();
    }

    private static void BringRunToFront(GameRun run)
    {
        IntPtr window = IntPtr.Zero;
        if (run.IsApp && run.Explorer) window = ExplorerWindows().FirstOrDefault();
        else
        {
            foreach (var p in run.IsApp ? Process.GetProcesses().ToList() : FindProcesses(run.Folder))
            {
                try
                {
                    var match = !run.IsApp || (ImagePath(p.Id) is { } path && string.Equals(path, run.Exe, StringComparison.OrdinalIgnoreCase));
                    if (window == IntPtr.Zero && match && p.MainWindowHandle != IntPtr.Zero) window = p.MainWindowHandle;
                }
                catch (Exception) { }
                finally { p.Dispose(); }
            }
        }
        if (window != IntPtr.Zero) System.Windows.Application.Current?.Dispatcher.Invoke(() => WindowFront.BringToFront(window));
    }

    /// <summary>Asks the app to close like the X button does; with <paramref name="force"/> (or when it ignores the request) its own process is ended.</summary>
    private static void CloseApp(GameRun run, bool force = false)
    {
        if (run.Explorer)
        {
            foreach (var w in ExplorerWindows()) PostMessage(w, WmClose, IntPtr.Zero, IntPtr.Zero);
            return; // explorer.exe itself is the Windows shell: never ended
        }
        var mine = new List<Process>();
        foreach (var p in Process.GetProcesses())
        {
            try { if (ImagePath(p.Id) is { } path && string.Equals(path, run.Exe, StringComparison.OrdinalIgnoreCase)) { mine.Add(p); continue; } }
            catch (Exception) { }
            p.Dispose();
        }
        if (!force) foreach (var p in mine) { try { p.CloseMainWindow(); } catch (Exception) { } }
        foreach (var p in mine)
        {
            try { if (force || !p.WaitForExit(3000)) p.Kill(entireProcessTree: false); }
            catch (Exception) { }
            finally { p.Dispose(); }
        }
    }
}
