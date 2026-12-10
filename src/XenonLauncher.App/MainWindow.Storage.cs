using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace XenonLauncher.App;

// Settings > Sistema > Armazenamento: free and used space of each drive (internal disk, microSD, other disks) with how much the games
// installed there take. A press on a drive lists its games, the biggest first. Sizes the stores did not report are measured in the background.
public partial class MainWindow
{
    private string? _storageDrive; // the root of the drive whose games are listed (null: the list of drives)
    private readonly Dictionary<string, long> _gameSizes = new();
    private bool _measuring;

    private static string FormatBytes(long bytes) =>
        bytes < 1024L * 1024 ? $"{Math.Max(bytes / 1024, 0)} KB" : bytes < 1024L * 1024 * 1024 ? $"{bytes / 1048576.0:0.#} MB" : $"{bytes / 1073741824.0:0.##} GB";

    private static long DirectorySize(string folder)
    {
        long total = 0;
        try
        {
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                try { total += file.Length; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return total;
    }

    private long GameSize(GameCard card) => card.Game.SizeOnDisk > 0 ? card.Game.SizeOnDisk : _gameSizes.TryGetValue(card.Key, out var size) ? size : 0;

    private IEnumerable<GameCard> GamesOn(string root) =>
        _all.Where(c => !c.Game.NotInstalled && c.Game.InstallPath is { Length: > 0 } path && string.Equals(Path.GetPathRoot(path), root, StringComparison.OrdinalIgnoreCase));

    /// <summary>Measures, once, the games whose size the store did not report (the rows update when it is done).</summary>
    private void MeasureGames(IEnumerable<GameCard> cards)
    {
        var todo = cards.Where(c => c.Game.SizeOnDisk <= 0 && !_gameSizes.ContainsKey(c.Key) && c.Game.InstallPath is { Length: > 0 }).ToList();
        if (todo.Count == 0 || _measuring) return;
        _measuring = true;
        _ = Task.Run(() =>
        {
            foreach (var card in todo)
            {
                var size = DirectorySize(card.Game.InstallPath!);
                lock (_gameSizes) _gameSizes[card.Key] = size;
            }
        }).ContinueWith(_ => Dispatcher.BeginInvoke(new Action(() =>
        {
            _measuring = false;
            if (SettingsPage.Visibility == Visibility.Visible && _section == "System") Rebuild(_rowIndex);
        })));
    }

    private UIElement UsageRight(string text, double fraction)
    {
        var box = new StackPanel { Width = 320 };
        box.Children.Add(new TextBlock { Text = text, FontSize = 20, Foreground = (Brush)FindResource("TextSoft"), HorizontalAlignment = HorizontalAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis });
        box.Children.Add(new ProgressBar { Style = (Style)FindResource("SlimBar"), Maximum = 1, Value = Math.Clamp(fraction, 0, 1), Margin = new Thickness(0, 8, 0, 0) });
        return box;
    }

    private void BuildStorageRows()
    {
        List<DriveInfo> drives;
        try { drives = DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        foreach (var drive in drives)
        {
            long total, free;
            try { total = drive.TotalSize; free = drive.AvailableFreeSpace; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            if (total <= 0) continue;
            var root = drive.RootDirectory.FullName;
            string label;
            try { label = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "" : " · " + drive.VolumeLabel; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { label = ""; }
            var games = GamesOn(root).ToList();
            var gamesBytes = games.Sum(GameSize);
            var sub = games.Count == 0 ? "Nenhum jogo instalado neste disco." : $"{FormatBytes(gamesBytes)} em jogos · {(games.Count == 1 ? "1 jogo" : games.Count + " jogos")}";
            var title = XenonLauncher.Core.AppTexts.T(drive.DriveType == DriveType.Removable ? "Cartão / removível" : "Disco") + " " + root.TrimEnd('\\') + label;
            AddRow(title, sub, UsageRight($"{FormatBytes(free)} livres de {FormatBytes(total)}", (total - free) / (double)total), games.Count == 0 ? null : () =>
            {
                _storageDrive = root;
                Rebuild(0);
            });
        }
    }

    private void BuildStorageDrive()
    {
        var root = _storageDrive!;
        var games = GamesOn(root).ToList();
        MeasureGames(games);
        foreach (var card in games.OrderByDescending(GameSize).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var size = GameSize(card);
            AddRow(card.Name, card.Game.Source, Text(size > 0 ? FormatBytes(size) : (_measuring ? "Medindo…" : "—")), null);
        }
        AddRow("Voltar", "Volta para as opções de Sistema.", null, () => { _storageDrive = null; Rebuild(0); });
    }
}
