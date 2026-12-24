using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using XenonLauncher.Core;
using XenonLauncher.Core.Epic;
using XenonLauncher.Core.Gog;
using XenonLauncher.Core.Steam;

namespace XenonLauncher.App;

// Game page: the page follows the game when it gets installed or uninstalled, and the Desinstalar button removes it
// (Steam and the games' own uninstallers ask for confirmation in their own window; the Epic launcher is opened on its library).
public partial class MainWindow
{
    private CancellationTokenSource? _uninstallCts;
    private bool _uninstallArmed;
    private DispatcherTimer? _uninstallDisarm;

    // ---- The page follows the game --------------------------------------------------------------------------------

    /// <summary>Called after the lists change: when the open game switched between installed and not installed, the page switches too (Instalar becomes Jogar at once).</summary>
    private void SyncDetail()
    {
        if (_detail is not { } open) return;
        GameCard? now = null;
        if (open.Game.NotInstalled) { if (_cards.TryGetValue(open.Key, out var installed)) now = installed; }
        else if (!_cards.ContainsKey(open.Key) && _niCards.TryGetValue(open.Key, out var gone)) now = gone;
        if (now is null || ReferenceEquals(now, open)) return;

        open.PropertyChanged -= OnDetailCardChanged;
        _detail = now;
        now.PropertyChanged += OnDetailCardChanged;
        now.EnsureWideLoaded();
        now.EnsureCoverLoaded();
        DChip.Text = "✓  " + (now.Game.NotInstalled ? "Você tem este jogo" : "Instalado no seu computador");
        DetailPlay.Content = now.Game.NotInstalled ? "Instalar" : "Jogar";
        DetailBg.Source = now.HeroArt ?? DetailBg.Source;
        UpdateUninstallButton(now);
        BuildInfo(now, null);
        _ = LoadDetailsAsync(now, _detailVersion);
    }

    private static bool FromStore(Game game) => game.Source is "Steam" or "Epic" or "GOG";

    private void UpdateUninstallButton(GameCard card)
    {
        DisarmUninstall();
        DetailUninstall.Visibility = !card.Game.NotInstalled && (FromStore(card.Game) || card.Game.Source == "Manual") ? Visibility.Visible : Visibility.Collapsed;
        DetailUninstallText.Text = UninstallLabel();
        UpdateUpdateButton(card);
        DetailAch.Visibility = (card.Game.Source == "Steam" || (RaOn(card.Game) && !card.Game.NotInstalled)) ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>"Atualizar" shows while an installed Epic / GOG game has a newer build.</summary>
    private void UpdateUpdateButton(GameCard card) =>
        DetailUpdate.Visibility = !card.Game.NotInstalled && GameUpdates.Has(card.Game) ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The trophy next to the gear: the achievements of this game, on the Conquistas page.</summary>
    private void OnDetailAchievements(object sender, RoutedEventArgs e)
    {
        if (_detail is not { } card) return;
        ShowPage("Achievements");
        OpenAchGame(card);
    }

    private void OnUpdateGameClick(object sender, RoutedEventArgs e)
    {
        if (_detail is not { } card) return;
        App.Downloads.Update(card);
        Say($"Atualizando {card.Name}. Acompanhe em Downloads.");
    }

    private void OnGamesWithUpdate(IReadOnlyList<string> names)
    {
        var text = names.Count == 1 ? $"{names[0]} tem uma atualização." : $"{names.Count} jogos têm atualização: {string.Join(", ", names.Take(3))}{(names.Count > 3 ? "…" : "")}.";
        _notes.Add("Atualização disponível", text, "");
        UpdateBell();
        Say(text);
    }

    private void DisarmUninstall()
    {
        _uninstallArmed = false;
        _uninstallDisarm?.Stop();
        DetailUninstallText.Text = UninstallLabel();
    }

    private string UninstallLabel() => _detail?.Game.Source == "Manual" ? "Remover da lista" : "Desinstalar";

    // ---- Button -----------------------------------------------------------------------------------------------------

    private async void OnUninstallClick(object sender, RoutedEventArgs e)
    {
        if (_detail is not { } card || card.Game.NotInstalled) return;
        var game = card.Game;

        // A press that deletes things asks once more (like the power menu): the second press within 6 seconds goes ahead.
        if (!_uninstallArmed)
        {
            _uninstallArmed = true;
            DetailUninstallText.Text = game.Source == "Manual" ? "Aperte de novo para remover" : "Aperte de novo para desinstalar";
            _uninstallDisarm ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            _uninstallDisarm.Tick -= OnDisarmTick;
            _uninstallDisarm.Tick += OnDisarmTick;
            _uninstallDisarm.Start();
            return;
        }
        DisarmUninstall();

        if (game.Source == "Manual")
        {
            // Only the entry goes away: the game's files are not touched.
            App.Settings.ManualGames.RemoveAll(g => g.Id == game.Id);
            App.Store.Save(App.Settings);
            CloseDetails();
            Say($"{card.Name} saiu da lista (o jogo não foi apagado do computador).");
            _ = RefreshAsync();
            return;
        }
        if (game.Source == "Steam")
        {
            try { Process.Start(new ProcessStartInfo(SteamDownloads.UninstallUri(game.Id)) { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException)
            {
                Say("Não consegui abrir a Steam. Ela está instalada?");
                return;
            }
            Say($"Confirme a desinstalação de {card.Name} na janela da Steam (ela pede mouse ou Enter).");
        }
        else if (game.Source == "Epic")
        {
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
                WatchUninstall(game);
                return;
            }
        }
        else if (game.Source == "GOG")
        {
            if (App.Settings.GogInstalls.FirstOrDefault(g => g.Id == game.Id) is { } own)
            {
                if (!UninstallOwnGogGame(card, own)) return;
                WatchUninstall(game);
                return;
            }
            if (GogProvider.FindUninstaller(game) is not { } uninstaller)
            {
                Say($"Não encontrei o desinstalador de {card.Name}. Desinstale pelo Windows (Configurações > Aplicativos).");
                return;
            }
            try { Process.Start(new ProcessStartInfo(uninstaller) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(uninstaller)! })?.Dispose(); }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                Say($"Não consegui abrir o desinstalador de {card.Name}.");
                return;
            }
            Say($"Confirme a desinstalação de {card.Name} na janela que abriu (ela pede mouse ou teclado).");
        }
        else return;

        WatchUninstall(game);
        await Task.CompletedTask;
    }

    private void OnDisarmTick(object? sender, EventArgs e) => DisarmUninstall();

    /// <summary>A GOG game the launcher installed itself has no uninstaller: its folder (inside Games\GOG) is removed.</summary>
    private bool UninstallOwnGogGame(GameCard card, GogOwnInstall own)
    {
        var root = Path.GetFullPath(DownloadCenter.GogGamesRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var folder = Path.GetFullPath(own.Folder);
        if (!folder.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            Say($"Não encontrei o desinstalador de {card.Name}. Apague a pasta do jogo à mão.");
            return false;
        }
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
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
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! })?.Dispose();
                await Task.Delay(TimeSpan.FromSeconds(12));
            }
            Process.Start(new ProcessStartInfo(EpicAccountClient.LibraryPageUri) { UseShellExecute = true })?.Dispose();
            Say($"No Epic Games Launcher, abra o menu (⋯) de {card.Name} na Biblioteca e escolha Desinstalar.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Say("Não consegui abrir o Epic Games Launcher. Ele está instalado?");
        }
    }

    /// <summary>Waits (up to 15 minutes) for the game to leave the installed games, then updates the lists; the page switches to Instalar by itself.</summary>
    private async void WatchUninstall(Game game)
    {
        _uninstallCts?.Cancel();
        var cts = _uninstallCts = new CancellationTokenSource();
        var key = GameSorter.Key(game);
        try
        {
            if (!string.IsNullOrEmpty(game.InstallPath) && game.Source == "GOG" && !Directory.Exists(game.InstallPath))
            {
                while (_refreshing) await Task.Delay(100, cts.Token);
                await RefreshAsync();
            }
            for (var tick = 1; tick <= 180; tick++)
            {
                if (!_all.Any(c => c.Key == key && !c.Game.NotInstalled)) break;
                await Task.Delay(TimeSpan.FromSeconds(5), cts.Token);
                var folderGone = !string.IsNullOrEmpty(game.InstallPath) && !Directory.Exists(game.InstallPath);
                if (folderGone || tick % 6 == 0)
                {
                    while (_refreshing) await Task.Delay(100, cts.Token);
                    await RefreshAsync();
                }
            }
            if (_all.Any(c => c.Key == key && !c.Game.NotInstalled)) return; // still installed: the user gave up

            await RefreshNotInstalledAsync();
            var message = $"{game.Name} desinstalado.";
            _notes.Add("Jogo desinstalado", message, "");
            UpdateBell();
            Say(message);
            SyncDetail();
        }
        catch (OperationCanceledException) { /* a newer uninstall took over */ }
    }
}
