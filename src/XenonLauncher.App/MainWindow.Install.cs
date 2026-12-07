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

    // ---- List of not-installed games ----------------------------------------------------------------------------

    private async Task RefreshNotInstalledAsync()
    {
        if (_niRefreshing) return;
        if (!App.Settings.ShowNotInstalled)
        {
            _notInstalled = new();
            if (_page == "Library") ApplyLibraryView();
            await DownloadArtAsync(_all.Select(c => c.Game).ToList(), new List<Game>());
            return;
        }
        _niRefreshing = true;
        try
        {
            var installed = _all.Select(c => c.Game).ToList();
            if (await _library.SyncAccountsAsync()) _notes.Add("Contas atualizadas", "Li de novo as bibliotecas da Epic e da GOG.", "");
            var games = await _library.LoadNotInstalledAsync(installed);
            ApplyNotInstalled(games);

            await DownloadArtAsync(installed, games);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or UnauthorizedAccessException) { }
        finally { _niRefreshing = false; }
    }

    /// <summary>Downloads the missing covers and wallpapers (Steam, then Epic, then GOG) and shows the new ones.</summary>
    private async Task DownloadArtAsync(List<Game> installed, List<Game> notInstalled)
    {
        _artTimer.Tick -= OnArtTick;
        _artTimer.Tick += OnArtTick;
        _artTimer.Start();
        try
        {
            if (!await _library.DownloadArtAsync(installed, notInstalled)) return;
            Reconcile(await _library.LoadAsync());
            Rebuild();
            if (App.Settings.ShowNotInstalled) ApplyNotInstalled(await _library.LoadNotInstalledAsync(_all.Select(c => c.Game).ToList()));
            _notes.Add("Capas atualizadas", "Baixei capas e wallpapers novos para a sua biblioteca.", "\uE91B");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or UnauthorizedAccessException) { }
        finally { _artTimer.Stop(); UpdateBell(); RefreshArtCard(); }
    }

    private void OnArtTick(object? sender, EventArgs e) => RefreshArtCard();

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
        SyncDetail();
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

    private void InstallGame(GameCard card) => App.Downloads.Install(card);
}
