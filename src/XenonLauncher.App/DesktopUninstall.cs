using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using XenonLauncher.Core;
using XenonLauncher.Core.Epic;
using XenonLauncher.Core.Gog;
using XenonLauncher.Core.Steam;

namespace XenonLauncher.App;

// Desktop mode: the Desinstalar button of the details panel (Steam, Epic and GOG; "remove from the list" for games added by hand).
public partial class DesktopWindow
{
    private CancellationTokenSource? _uninstallCts;

    private void OnUpdateGameClick(object sender, RoutedEventArgs e)
    {
        if (_selected is { } card) UpdateHere(card);
    }

    private static bool CanUninstall(Game game) => !game.NotInstalled && (game.Source is "Steam" or "Epic" or "GOG" or "Manual");

    private async void OnUninstallClick(object sender, RoutedEventArgs e)
    {
        if (_selected is not { } card || card.Game.NotInstalled) return;
        var game = card.Game;
        var manual = game.Source == "Manual";
        var ask = manual
            ? $"Remover {card.Name} da lista? O jogo não será apagado do computador."
            : game.Source == "Epic" && Legendary.IsInstalledByLegendary(game.Id) || App.Settings.GogInstalls.Any(g => g.Id == game.Id)
                ? $"Desinstalar {card.Name}? A pasta do jogo será apagada."
                : $"Desinstalar {card.Name}?";
        if (MessageBox.Show(this, AppTexts.T(ask), AppTexts.T(manual ? "Remover da lista" : "Desinstalar"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        if (manual)
        {
            // Only the entry goes away: the game's files are not touched.
            App.Settings.ManualGames.RemoveAll(g => g.Id == game.Id);
            App.Store.Save(App.Settings);
            Say($"{card.Name} saiu da lista (o jogo não foi apagado do computador).");
            _ = RefreshAsync();
            return;
        }

        switch (game.Source)
        {
            case "Steam":
                try { Process.Start(new ProcessStartInfo(SteamDownloads.UninstallUri(game.Id)) { UseShellExecute = true })?.Dispose(); }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException) { Say("Não consegui abrir a Steam. Ela está instalada?"); return; }
                Say($"Confirme a desinstalação de {card.Name} na janela da Steam.");
                break;

            case "Epic":
                if (Legendary.IsInstalledByLegendary(game.Id))
                {
                    Say($"Desinstalando {card.Name}…");
                    var ok = false;
                    try { ok = await Legendary.UninstallAsync(game.Id); }
                    catch (Exception ex) when (ex is IOException or Win32Exception or InvalidOperationException) { }
                    if (!ok) { Say($"Não consegui desinstalar {card.Name}."); return; }
                    try { if (!string.IsNullOrEmpty(game.InstallPath) && Directory.Exists(game.InstallPath)) Directory.Delete(game.InstallPath, true); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
                else
                {
                    OpenEpicLibrary(card);
                }
                break;

            case "GOG":
                if (App.Settings.GogInstalls.FirstOrDefault(g => g.Id == game.Id) is { } own)
                {
                    if (!UninstallOwnGogGame(card, own)) return;
                    break;
                }
                if (GogProvider.FindUninstaller(game) is not { } uninstaller)
                {
                    Say($"Não encontrei o desinstalador de {card.Name}. Desinstale pelo Windows (Configurações > Aplicativos).");
                    return;
                }
                try { Process.Start(new ProcessStartInfo(uninstaller) { UseShellExecute = true, WorkingDirectory = System.IO.Path.GetDirectoryName(uninstaller)! })?.Dispose(); }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { Say($"Não consegui abrir o desinstalador de {card.Name}."); return; }
                Say($"Confirme a desinstalação de {card.Name} na janela que abriu.");
                break;

            default:
                return;
        }
        WatchUninstall(game);
    }

    /// <summary>A GOG game the launcher installed itself has no uninstaller: its folder (inside Games\GOG) is removed.</summary>
    private bool UninstallOwnGogGame(GameCard card, GogOwnInstall own)
    {
        var root = System.IO.Path.GetFullPath(DownloadCenter.GogGamesRoot).TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar;
        var folder = System.IO.Path.GetFullPath(own.Folder);
        if (!folder.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            Say($"Não encontrei o desinstalador de {card.Name}. Apague a pasta do jogo à mão.");
            return false;
        }
        try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say($"Não consegui apagar a pasta de {card.Name}. Feche o jogo e tente de novo.");
            return false;
        }
        App.Settings.GogInstalls.RemoveAll(g => g.Id == own.Id);
        LibraryService.SaveSettings();
        return true;
    }

    /// <summary>The Epic launcher has no direct uninstall link, so it opens on the library, where the game's menu has Uninstall.</summary>
    private async void OpenEpicLibrary(GameCard card)
    {
        try
        {
            if (!EpicProvider.IsLauncherRunning() && EpicProvider.FindLauncherExe() is { } exe)
            {
                Say("Abrindo o Epic Games Launcher…");
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = System.IO.Path.GetDirectoryName(exe)! })?.Dispose();
                await Task.Delay(TimeSpan.FromSeconds(12));
            }
            Process.Start(new ProcessStartInfo(EpicAccountClient.LibraryPageUri) { UseShellExecute = true })?.Dispose();
            Say($"No Epic Games Launcher, abra o menu (⋯) de {card.Name} na Biblioteca e escolha Desinstalar.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { Say("Não consegui abrir o Epic Games Launcher. Ele está instalado?"); }
    }

    /// <summary>Waits (up to 15 minutes) for the game to leave the installed games, reading the library again now and then.</summary>
    private async void WatchUninstall(Game game)
    {
        _uninstallCts?.Cancel();
        var cts = _uninstallCts = new CancellationTokenSource();
        var key = GameSorter.Key(game);
        try
        {
            while (_refreshing) await Task.Delay(100, cts.Token);
            await RefreshAsync();
            for (var tick = 1; tick <= 180 && _installed.ContainsKey(key); tick++)
            {
                await Task.Delay(TimeSpan.FromSeconds(5), cts.Token);
                var folderGone = !string.IsNullOrEmpty(game.InstallPath) && !Directory.Exists(game.InstallPath);
                if (folderGone || tick % 6 == 0)
                {
                    while (_refreshing) await Task.Delay(100, cts.Token);
                    await RefreshAsync();
                }
            }
            if (!_installed.ContainsKey(key)) Say($"{game.Name} desinstalado.");
        }
        catch (OperationCanceledException) { /* a newer uninstall took over */ }
    }
}
