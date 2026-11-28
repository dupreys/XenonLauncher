using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using XenonLauncher.Core;
using XenonLauncher.Core.Epic;
using XenonLauncher.Core.Gog;
using XenonLauncher.Core.Steam;

namespace XenonLauncher.App;

// Games of the accounts that are not installed: Steam asks for the disk, GOG downloads straight into a folder, Epic opens its launcher.
public partial class MainWindow
{
    private List<GameCard> _notInstalled = new();
    private readonly Dictionary<string, GameCard> _niCards = new();
    private bool _niRefreshing;
    private readonly Dictionary<string, (string Name, DateTime Since)> _epicInstalling = new(StringComparer.OrdinalIgnoreCase);
    private bool _gogBusy;

    // ---- List of not-installed games ----------------------------------------------------------------------------

    private async Task RefreshNotInstalledAsync()
    {
        if (_niRefreshing) return;
        if (!App.Settings.ShowNotInstalled)
        {
            _notInstalled = new();
            if (_page == "Library") ApplyLibraryView();
            return;
        }
        _niRefreshing = true;
        try
        {
            var installed = _all.Select(c => c.Game).ToList();
            if (await _library.SyncAccountsAsync()) _notes.Add("Contas atualizadas", "Li de novo as bibliotecas da Epic e da GOG.", "");
            var games = await _library.LoadNotInstalledAsync(installed);
            ApplyNotInstalled(games);

            // Covers come from the web: when something new was saved, build the list again.
            if (await _library.DownloadNotInstalledCoversAsync(games))
                ApplyNotInstalled(await _library.LoadNotInstalledAsync(installed));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or UnauthorizedAccessException) { }
        finally { _niRefreshing = false; }
    }

    private void ApplyNotInstalled(List<Game> games)
    {
        var seen = new HashSet<string>();
        var list = new List<GameCard>(games.Count);
        foreach (var game in games)
        {
            var key = GameSorter.Key(game);
            if (!seen.Add(key)) continue;
            if (_niCards.TryGetValue(key, out var card)) card.Update(game);
            else _niCards[key] = card = new GameCard(game);
            list.Add(card);
        }
        foreach (var gone in _niCards.Keys.Where(k => !seen.Contains(k)).ToList()) _niCards.Remove(gone);
        _notInstalled = list;
        if (_page == "Library") ApplyLibraryView();
    }

    private bool IsStoreTab(string tab) => tab is "Steam" or "Epic" or "GOG";

    private string NotInstalledEmptyText(string store) => store switch
    {
        "Steam" when !App.Settings.ShowNotInstalled => "Nenhum jogo instalado da Steam.",
        "Steam" when _library.NotInstalledProblem == "noid" => "Não achei a sua conta da Steam neste computador. Entre na Steam e abra o XenonLauncher de novo.",
        "Steam" when _library.NotInstalledProblem == "fetch" => "Não consegui ler os seus jogos da Steam. Deixe os \"Detalhes do jogo\" públicos no perfil ou coloque a chave da Steam Web API em Configurações > Integrações.",
        "Epic" when !LibraryService.EpicConnected => "Entre na sua conta da Epic em Configurações > Integrações para ver os jogos que você ainda não instalou.",
        "GOG" when !LibraryService.GogConnected => "Entre na sua conta da GOG em Configurações > Integrações para ver os jogos que você ainda não instalou.",
        _ => "Nenhum jogo aqui.",
    };

    /// <summary>GOG shows only with games installed from it or a connected account; Epic and Steam always show.</summary>
    private bool GogTabVisible() => LibraryService.GogConnected || _all.Any(c => c.Game.Source == "GOG");

    // ---- Install on A / Start ---------------------------------------------------------------------------------------

    private void InstallGame(GameCard card)
    {
        switch (card.Game.Source)
        {
            case "Epic": _ = InstallEpicGameAsync(card); break;
            case "GOG": _ = InstallGogGameAsync(card); break;
            default: InstallSteamGame(card); break;
        }
    }

    /// <summary>Asks the Steam client to install the game: Steam shows its own window to pick the disk.</summary>
    private void InstallSteamGame(GameCard card)
    {
        try { Process.Start(new ProcessStartInfo(SteamDownloads.InstallUri(card.Game.Id)) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException)
        {
            Say("Não consegui abrir a Steam. Ela está instalada?");
            return;
        }
        _notes.Add("Instalação pedida", $"Pedi à Steam para instalar {card.Name}.", "");
        UpdateBell();
        Say($"Pedi à Steam para instalar {card.Name}. Escolha o disco na janela dela.");
        ScheduleRefresh();
    }

    /// <summary>Opens the Epic Games Launcher (the Epic launcher does the download) and follows the install until the game shows up as installed.</summary>
    private async Task InstallEpicGameAsync(GameCard card)
    {
        var game = card.Game;
        var uri = !string.IsNullOrEmpty(game.CatalogNamespace) && !string.IsNullOrEmpty(game.CatalogItemId)
            ? EpicAccountClient.InstallUri(game.CatalogNamespace, game.CatalogItemId, game.Id)
            : EpicAccountClient.LibraryPageUri;
        try
        {
            // A request sent while the Epic launcher is closed is dropped: start it first and give it time to get ready.
            if (!EpicProvider.IsLauncherRunning() && EpicProvider.FindLauncherExe() is { } exe)
            {
                Say("Abrindo o Epic Games Launcher… o pedido de instalação vai em seguida.");
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! })?.Dispose();
                await Task.Delay(TimeSpan.FromSeconds(12));
            }
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Say("Não consegui abrir o Epic Games Launcher. Ele está instalado?");
            return;
        }
        _epicInstalling[game.Id] = (card.Name, DateTime.UtcNow);
        _notes.Add("Instalação pedida", $"Pedi ao Epic Games Launcher para instalar {card.Name}.", "");
        UpdateBell();
        Say($"Pedi ao Epic Games Launcher para instalar {card.Name}. Confirme a pasta lá; aviso no sino quando terminar.");
        _ = WatchEpicInstallsAsync();
    }

    private bool _epicWatching;

    private async Task WatchEpicInstallsAsync()
    {
        if (_epicWatching) return;
        _epicWatching = true;
        try
        {
            while (_epicInstalling.Count > 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(20));
                if (EpicProvider.DefaultManifestDirectory() is not { } dir || !Directory.Exists(dir)) continue;
                var installed = await Task.Run(() => EpicProvider.ReadInstalledGames(dir).Select(g => g.Id).ToHashSet(StringComparer.OrdinalIgnoreCase));
                foreach (var (id, info) in _epicInstalling.ToList())
                {
                    if (installed.Contains(id))
                    {
                        _epicInstalling.Remove(id);
                        _notes.Add("Instalação concluída", $"{info.Name} terminou de instalar (Epic).", "");
                        UpdateBell();
                        if (IsActive) Say($"{info.Name} terminou de instalar.");
                        await RefreshAsync();
                    }
                    else if (DateTime.UtcNow - info.Since > TimeSpan.FromHours(12)) _epicInstalling.Remove(id);
                }
            }
        }
        finally { _epicWatching = false; }
    }

    /// <summary>After asking Steam to install, the lists load again a little later (and when the launcher comes back to the front).</summary>
    private async void ScheduleRefresh()
    {
        await Task.Delay(TimeSpan.FromSeconds(45));
        await RefreshAsync();
    }

    // ---- GOG ---------------------------------------------------------------------------------------------------------

    private static string GogGamesRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Games", "GOG");

    private static string FormatBytes(long bytes) =>
        bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} GB" : bytes >= 1L << 20 ? $"{bytes / (double)(1L << 20):0} MB" : bytes > 0 ? $"{bytes / 1024} KB" : "0 MB";

    private CancellationTokenSource? _gogCancel;

    /// <summary>
    /// GOG has no install command: the files come straight from GOG's servers, chunk by chunk, into Games\GOG\&lt;game&gt;.
    /// If that does not work for the game, the offline installer is downloaded; as a last resort GOG Galaxy or the store page opens.
    /// </summary>
    private async Task InstallGogGameAsync(GameCard card)
    {
        if (_gogBusy) { Say("Já há um download da GOG em andamento. Espere terminar."); return; }
        var tokens = await _library.FreshGogTokensAsync();
        if (tokens is null) { OpenGogFallback(card); return; }

        _gogBusy = true;
        _gogCancel = new CancellationTokenSource();
        try
        {
            if (await TryInstallGogDirectAsync(card, tokens)) return;
            await InstallGogOfflineAsync(card, tokens);
        }
        catch (GogSignInException ex) { Say(ex.Message); }
        finally
        {
            _gogBusy = false;
            _gogCancel?.Dispose();
            _gogCancel = null;
        }
    }

    /// <summary>True when the game was handled (installed or reported to the user); false to try the offline installer.</summary>
    private async Task<bool> TryInstallGogDirectAsync(GameCard card, GogTokens tokens)
    {
        var game = card.Game;
        var lang = CultureInfo.CurrentUICulture.Name;
        var languages = lang.StartsWith("pt", StringComparison.OrdinalIgnoreCase) ? new[] { "pt-BR", "en-US" }
            : lang.StartsWith("es", StringComparison.OrdinalIgnoreCase) ? new[] { "es-ES", "es-MX", "en-US" } : new[] { "en-US" };
        var downloader = new GogDownloader(LibraryService.DownloadHttp);

        GogInstallPlan plan;
        try
        {
            Say($"Preparando a instalação de {card.Name}…");
            plan = await downloader.PlanAsync(tokens, game.Id, languages);
        }
        catch (Exception ex) when (ex is GogUnsupportedException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return false;
        }

        var folder = Path.Combine(GogGamesRoot, plan.InstallDirectory);
        try
        {
            Directory.CreateDirectory(GogGamesRoot);
            var free = new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace;
            if (free < plan.DiskSize + (500L << 20))
            {
                Say($"Pouco espaço em disco para instalar {card.Name} (precisa de {FormatBytes(plan.DiskSize)}).");
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { /* cannot tell: try anyway */ }

        _notes.Add("Download iniciado", $"{card.Name} ({FormatBytes(plan.DownloadSize)}) está sendo baixado para Games\\GOG.", "");
        UpdateBell();
        Say($"Baixando {card.Name} ({FormatBytes(plan.DownloadSize)}) para a pasta Games\\GOG.");
        var lastPercent = 0;
        var progress = new Progress<(long Done, long Total)>(p =>
        {
            if (p.Total <= 0) return;
            var percent = (int)(p.Done * 100 / p.Total);
            if (percent >= lastPercent + 10 && IsActive)
            {
                lastPercent = percent / 10 * 10;
                Say($"{card.Name}: {lastPercent}% baixado.");
            }
        });

        try
        {
            await downloader.DownloadAsync(plan, game.Id, folder, () => _library.FreshGogTokensAsync(), progress, null, _gogCancel!.Token);
        }
        catch (OperationCanceledException)
        {
            try { Directory.Delete(folder, true); } catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            Say($"Download de {card.Name} cancelado.");
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            try { Directory.Delete(folder, true); } catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            Say($"Não consegui instalar {card.Name} direto. Tentando o instalador offline.");
            return false;
        }

        var record = GogOwnInstall.FromInfo(folder, game.Id, card.Name, plan.BuildVersion);
        if (record is null)
        {
            Say($"{card.Name} foi baixado, mas não achei o programa do jogo em Games\\GOG.");
            return true;
        }
        App.Settings.GogInstalls.RemoveAll(g => g.Id == game.Id);
        App.Settings.GogInstalls.Add(record);
        LibraryService.SaveSettings();

        while (_refreshing) await Task.Delay(100);
        await RefreshAsync();
        _notes.Add("Instalação concluída", $"{card.Name} instalado (GOG).", "");
        UpdateBell();
        Say($"{card.Name} instalado. Ele já está na aba GOG.");
        return true;
    }

    /// <summary>Downloads the game's offline installer (the .exe and its .bin parts) and starts it.</summary>
    private async Task InstallGogOfflineAsync(GameCard card, GogTokens tokens)
    {
        try
        {
            var lang = CultureInfo.CurrentUICulture.Name;
            var wanted = lang.StartsWith("pt", StringComparison.OrdinalIgnoreCase) ? new[] { "Portugu", "Brazil" } : Array.Empty<string>();
            var files = await GogInstallers.GetInstallersAsync(LibraryService.Web, tokens, card.Game.Id, wanted);
            if (files.Count == 0) { OpenGogFallback(card); return; }

            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "GOG", GogInstallers.SafeFileName(card.Name));
            Directory.CreateDirectory(folder);
            var total = files.Sum(f => f.Size);
            Say($"Baixando o instalador de {card.Name} ({FormatBytes(total)}). Aviso no sino quando terminar.");

            string? installer = null;
            foreach (var file in files)
            {
                var path = Path.Combine(folder, GogInstallers.SafeFileName(file.Name));
                if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) installer ??= path;
                if (File.Exists(path) && file.Size > 0 && new FileInfo(path).Length == file.Size) continue;

                tokens = await _library.FreshGogTokensAsync() ?? throw new GogSignInException("A sessão da GOG expirou. Entre de novo em Configurações.");
                var url = await GogInstallers.ResolveAsync(LibraryService.Web, tokens, file.ManualUrl);
                if (url is null) throw new HttpRequestException("no download address");

                var part = path + ".part";
                using (var response = await LibraryService.DownloadHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, _gogCancel!.Token))
                {
                    response.EnsureSuccessStatusCode();
                    await using var source = await response.Content.ReadAsStreamAsync(_gogCancel.Token);
                    await using var target = File.Create(part);
                    await source.CopyToAsync(target, 256 * 1024, _gogCancel.Token);
                }
                File.Move(part, path, overwrite: true);
            }

            _notes.Add("Instalador baixado", $"{card.Name}: instalador baixado em Downloads\\GOG.", "");
            UpdateBell();
            Say($"{card.Name} baixado. Abrindo o instalador…");
            if (installer is not null) Process.Start(new ProcessStartInfo(installer) { UseShellExecute = true, WorkingDirectory = folder })?.Dispose();
            else Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            Say($"Não consegui baixar o instalador de {card.Name}. Abri a alternativa.");
            OpenGogFallback(card);
        }
    }

    /// <summary>No installer to download: open GOG Galaxy (install from its library) or the game's page in the store.</summary>
    private void OpenGogFallback(GameCard card)
    {
        try
        {
            if (LibraryService.GalaxyExe is { } exe)
            {
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! })?.Dispose();
                Say($"Abri o GOG Galaxy. Procure {card.Name} na sua biblioteca e clique em Instalar.");
                return;
            }
            Process.Start(new ProcessStartInfo(GogAccountClient.StorePageUrl(card.Game.Slug)) { UseShellExecute = true })?.Dispose();
            Say($"Abri a página de {card.Name} na GOG. Instale o GOG Galaxy ou baixe o instalador de lá.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { Say("Não consegui abrir a GOG."); }
    }
}
