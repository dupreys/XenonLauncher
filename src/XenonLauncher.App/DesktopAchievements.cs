using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using XenonLauncher.Core.Epic;
using XenonLauncher.Core.GameAchievements;
using XenonLauncher.Core.Settings;

namespace XenonLauncher.App;

// Desktop mode, "Conquistas": the games of Steam and Epic on the left, the achievements of the chosen game on the right
// (progress bar, filters, icon, description, date unlocked and how rare each one is).
public partial class DesktopWindow
{
    private readonly Dictionary<string, (DateTime At, AchievementSet Set)> _achCache = new();
    private CancellationTokenSource? _achCts;
    private AchievementSet? _achShown;
    private string _achFilter = "All";
    private bool _achFilling;
    private const int AchLimit = 300;

    // ---- Summary of every game (how many achievements, how many unlocked), kept on disk ------------------------------------

    public sealed record AchCount(int Unlocked, int Total, DateTime At);

    private Dictionary<string, AchCount>? _achSummary;
    private CancellationTokenSource? _scanCts;
    private bool _scanning;
    private int _scanDone, _scanTotal;
    private readonly DispatcherTimer _sortTimer = new() { Interval = TimeSpan.FromMilliseconds(1500) };

    private static string AchSummaryFile => Path.Combine(SettingsStore.DefaultDirectory, "cache", "ach-summary.json");

    private Dictionary<string, AchCount> Summaries()
    {
        if (_achSummary is not null) return _achSummary;
        try { _achSummary = File.Exists(AchSummaryFile) ? JsonSerializer.Deserialize<Dictionary<string, AchCount>>(File.ReadAllText(AchSummaryFile)) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return _achSummary ??= new();
    }

    private void SaveSummaries()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(AchSummaryFile)!);
            File.WriteAllText(AchSummaryFile, JsonSerializer.Serialize(Summaries()));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void Remember(GameCard card, AchievementSet set)
    {
        if (set.Problem is not (null or "noprogress" or "none")) return;
        var unlocked = set.Problem == "noprogress" ? 0 : set.UnlockedCount;
        Summaries()[card.Key] = new AchCount(unlocked, set.Items.Count, DateTime.UtcNow);
        card.SetAchievements(unlocked, set.Items.Count);
    }

    /// <summary>Reads the achievement count of every Steam and Epic game in the background (a few at a time), so the list can put the games with the most achievements first.</summary>
    private async Task ScanAchievementsAsync()
    {
        if (_scanning) return;
        _scanning = true;
        var cts = _scanCts = new CancellationTokenSource();
        try
        {
            var known = Summaries();
            var todo = AllCards.Where(c => c.Game.Source is "Steam" or "Epic")
                .Where(c => !known.TryGetValue(c.Key, out var s) || DateTime.UtcNow - s.At > TimeSpan.FromDays(s.Total > 0 ? 7 : 30))
                .OrderBy(c => c.Game.Source == "Steam" ? 0 : 1).ThenByDescending(Minutes).ToList();
            if (todo.Count == 0) return;
            _scanTotal = todo.Count;
            _scanDone = 0;

            EpicTokens? epic = null;
            if (todo.Any(c => c.Game.Source == "Epic")) { try { epic = await _library.FreshEpicTokensAsync(); } catch (Exception) { } }
            var steamId = SteamId();
            var epicClient = new EpicAchievementsClient(LibraryService.Web);
            var blocked = 0; // answers in a row saying the profile is private: stop asking instead of hammering Steam
            using var gate = new SemaphoreSlim(4);

            _sortTimer.Tick -= OnSortTick;
            _sortTimer.Tick += OnSortTick;
            _sortTimer.Start();

            await Task.WhenAll(todo.Select(async card =>
            {
                await gate.WaitAsync();
                try
                {
                    if (cts.IsCancellationRequested || blocked >= 8) return;
                    await Task.Delay(120, cts.Token);
                    AchievementSet set;
                    try
                    {
                        set = card.Game.Source == "Steam"
                            ? await SteamAchievements.FetchAsync(LibraryService.Web, card.Game, steamId, App.Settings.SteamWebApiKey, cts.Token)
                            : await epicClient.FetchAsync(epic, card.Game.CatalogNamespace, "pt-BR", cts.Token);
                    }
                    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or EpicSignInException or OperationCanceledException) { return; }

                    if (card.Game.Source == "Steam") blocked = set.Problem is "private" or "noid" ? blocked + 1 : 0;
                    Remember(card, set);
                }
                catch (OperationCanceledException) { }
                finally
                {
                    _scanDone++;
                    if (_scanDone % 25 == 0) SaveSummaries();
                    gate.Release();
                }
            }));
        }
        finally
        {
            _scanning = false;
            _sortTimer.Stop();
            SaveSummaries();
            if (_nav == "Achievements") FillAchGames();
        }
    }

    private void OnSortTick(object? sender, EventArgs e)
    {
        if (_nav == "Achievements") FillAchGames();
    }

    private void ShowAchievementsPage()
    {
        FillAchGames();
        _ = ScanAchievementsAsync();
        if (AchGames.SelectedItem is null && !_achFilling) ShowAchHint();
    }

    private void ShowAchHint()
    {
        AchEmpty.Visibility = Visibility.Visible;
        AchHeader.Visibility = Visibility.Collapsed;
        AchScroll.Visibility = Visibility.Collapsed;
    }

    /// <summary>Games of the stores that have achievements to read (Steam and Epic): the ones with the most unlocked achievements on top, then the ones with the most achievements, then the most played. The search box filters them.</summary>
    private void FillAchGames()
    {
        var keep = (AchGames.SelectedItem as GameCard)?.Key;
        var query = SearchBox.Text.Trim();
        var list = AllCards.Where(c => c.Game.Source is "Steam" or "Epic")
            .Where(c => query.Length == 0 || Matches(c.Name, query))
            .ToList();
        var known = Summaries();
        foreach (var c in list) if (known.TryGetValue(c.Key, out var summary)) c.SetAchievements(summary.Unlocked, summary.Total);
        list = list.OrderByDescending(c => known.TryGetValue(c.Key, out var s) ? s.Unlocked : -1)
            .ThenByDescending(c => known.TryGetValue(c.Key, out var s) ? s.Total : -1)
            .ThenByDescending(Minutes).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        _achFilling = true;
        AchGames.ItemsSource = list;
        if (keep is not null && list.FirstOrDefault(c => c.Key == keep) is { } same) AchGames.SelectedItem = same;
        _achFilling = false;
        StatusText.Text = (list.Count == 1 ? "1 jogo" : $"{list.Count} jogos") + (_scanning ? $"   ·   lendo conquistas {_scanDone}/{_scanTotal}" : "");
    }

    private async void OnAchGameChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_achFilling || AchGames.SelectedItem is not GameCard card) return;
        await LoadAchievementsAsync(card);
    }

    private async Task LoadAchievementsAsync(GameCard card)
    {
        _achCts?.Cancel();
        var cts = _achCts = new CancellationTokenSource();
        var key = card.Key;

        AchEmpty.Visibility = Visibility.Collapsed;
        AchHeader.Visibility = Visibility.Visible;
        AchTitle.Text = card.Name;

        if (_achCache.TryGetValue(key, out var cached) && DateTime.UtcNow - cached.At < TimeSpan.FromMinutes(30))
        {
            ShowAchSet(cached.Set);
            return;
        }

        AchSummary.Text = "Carregando conquistas…";
        AchBar.Visibility = Visibility.Collapsed;
        AchFilters.Visibility = Visibility.Collapsed;
        AchScroll.Visibility = Visibility.Collapsed;
        AchList.Children.Clear();

        AchievementSet set;
        try
        {
            var game = card.Game;
            if (game.Source == "Steam")
                set = await SteamAchievements.FetchAsync(LibraryService.Web, game, SteamId(), App.Settings.SteamWebApiKey, cts.Token);
            else if (game.Source == "Epic")
            {
                var tokens = await _library.FreshEpicTokensAsync();
                set = await new EpicAchievementsClient(LibraryService.Web).FetchAsync(tokens, game.CatalogNamespace, "pt-BR", cts.Token);
            }
            else set = AchievementSet.Failed("source");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or EpicSignInException or OperationCanceledException)
        {
            set = AchievementSet.Failed("fetch");
        }
        if (cts.IsCancellationRequested) return;
        if (set.Problem is null or "noprogress" or "none") _achCache[key] = (DateTime.UtcNow, set);
        Remember(card, set);
        ShowAchSet(set);
    }

    private static string? AchProblemText(string? problem) => problem switch
    {
        "noid" => "Não achei a sua conta da Steam para ler as conquistas.",
        "private" => "Não consegui ler as conquistas. Se o seu perfil da Steam estiver privado, deixe \"Detalhes do jogo\" como Público (Steam > Perfil > Privacidade) e tente de novo.",
        "none" => "Este jogo não tem conquistas.",
        "signin" => "Entre na sua conta da Epic (modo tela cheia, Configurações > Integrações) para ver as conquistas.",
        "source" => "Conquistas só estão disponíveis para jogos da Steam e da Epic.",
        "fetch" => "Não consegui carregar as conquistas agora. Tente de novo mais tarde.",
        _ => null,
    };

    private void ShowAchSet(AchievementSet set)
    {
        _achShown = set;
        AchList.Children.Clear();
        if (set.Items.Count == 0)
        {
            AchBar.Visibility = Visibility.Collapsed;
            AchFilters.Visibility = Visibility.Collapsed;
            AchScroll.Visibility = Visibility.Collapsed;
            AchSummary.Text = AchProblemText(set.Problem) ?? "Sem conquistas para mostrar.";
            return;
        }

        var hasState = set.Problem != "noprogress";
        if (hasState)
        {
            var unlocked = set.UnlockedCount;
            AchBar.Visibility = Visibility.Visible;
            AchBar.Value = (double)unlocked / set.Items.Count;
            AchSummary.Text = $"{unlocked} de {set.Items.Count} conquistas · {(int)Math.Round(100.0 * unlocked / set.Items.Count)}%";
        }
        else
        {
            AchBar.Visibility = Visibility.Collapsed;
            AchSummary.Text = $"{set.Items.Count} conquistas. A Epic não liberou o seu progresso agora, então só a lista aparece.";
        }
        AchFilters.Visibility = hasState ? Visibility.Visible : Visibility.Collapsed;
        if (!hasState) _achFilter = "All";
        RenderAchList();
    }

    private void OnAchFilter(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tag }) return;
        _achFilter = tag;
        RenderAchList();
    }

    private void RenderAchList()
    {
        AchList.Children.Clear();
        AchScroll.Visibility = Visibility.Visible;
        AchScroll.ScrollToVerticalOffset(0);
        if (_achShown is not { } set) return;

        var hasState = set.Problem != "noprogress";
        var items = set.Items.Where(a => _achFilter switch { "Done" => a.Unlocked, "Locked" => !a.Unlocked, _ => true }).ToList();
        if (items.Count == 0)
        {
            AchList.Children.Add(Note(_achFilter == "Done" ? "Nenhuma conquista desbloqueada ainda." : "Todas as conquistas foram desbloqueadas."));
            return;
        }
        foreach (var a in items.Take(AchLimit)) AchList.Children.Add(AchRow(a, hasState));
        if (items.Count > AchLimit) AchList.Children.Add(Note($"Mostrando {AchLimit} de {items.Count} conquistas."));
    }

    private Border AchRow(Achievement a, bool hasState)
    {
        var icon = new Image { Stretch = Stretch.UniformToFill, Opacity = a.Unlocked || !hasState ? 1 : 0.5 };
        var frame = new Grid { Width = 52, Height = 52, VerticalAlignment = VerticalAlignment.Center };
        frame.SetResourceReference(Panel.BackgroundProperty, "DSelected");
        Round.SetRadius(frame, 6);
        frame.Children.Add(icon);
        if (!string.IsNullOrEmpty(a.IconUrl)) _ = SetAchIconAsync(icon, a.IconUrl);

        var text = new StackPanel { Margin = new Thickness(14, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = a.Hidden ? "Conquista oculta" : a.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var desc = a.Hidden ? "Continue jogando para descobrir." : a.Description ?? "";
        if (desc.Length > 0)
        {
            var line = Soft(desc);
            line.TextWrapping = TextWrapping.Wrap;
            line.TextTrimming = TextTrimming.None;
            line.MaxHeight = 40;
            text.Children.Add(line);
        }

        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 150 };
        if (hasState && a.Unlocked)
        {
            var date = Soft(a.UnlockedAt is { } at ? $"Desbloqueada em {at.LocalDateTime:dd/MM/yyyy}" : "Desbloqueada");
            date.HorizontalAlignment = HorizontalAlignment.Right;
            date.SetResourceReference(TextBlock.ForegroundProperty, "DAccent");
            right.Children.Add(date);
        }
        if (a.RarityPercent is { } rarity)
        {
            var rare = Soft($"{rarity:0.#}% dos jogadores");
            rare.HorizontalAlignment = HorizontalAlignment.Right;
            right.Children.Add(rare);
        }

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(frame);
        Grid.SetColumn(text, 1); grid.Children.Add(text);
        Grid.SetColumn(right, 2); grid.Children.Add(right);

        var row = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 6), Child = grid };
        row.SetResourceReference(Border.BackgroundProperty, "DHover");
        return row;
    }

    private static async Task SetAchIconAsync(Image target, string url)
    {
        if (await StorePictures.FetchAsync(url, 104) is { } image) target.Source = image;
    }
}
