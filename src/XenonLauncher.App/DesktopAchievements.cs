using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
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

    private int _achBusy;       // > 0 while the chosen game is loading: the background scan waits, so the page you are looking at comes first
    private int _renderToken;   // the rows of an old list stop being added when a newer list starts

    private static string AchDir => Path.Combine(SettingsStore.DefaultDirectory, "cache", "ach");

    internal static string AchFile(string key) =>
        Path.Combine(AchDir, Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key))) + ".json");

    /// <summary>The list of a game saved on the last visit, so the page opens at once while the new one is read.</summary>
    internal static (DateTime At, AchievementSet Set)? LoadAchDisk(string key)
    {
        try
        {
            var file = AchFile(key);
            if (!File.Exists(file)) return null;
            var set = JsonSerializer.Deserialize<AchievementSet>(File.ReadAllText(file));
            return set is { Items.Count: > 0 } ? (File.GetLastWriteTimeUtc(file), set) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    internal static void SaveAchDisk(string key, AchievementSet set)
    {
        if (set.Items.Count == 0 || set.Problem is not (null or "noprogress")) return;
        try
        {
            Directory.CreateDirectory(AchDir);
            File.WriteAllText(AchFile(key), JsonSerializer.Serialize(set));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static string SetSignature(AchievementSet s) => s.Items.Count + ":" + s.UnlockedCount + ":" + s.Problem;

    /// <summary>Just the numbers of a Steam game (how many achievements, how many unlocked) from the small Web API answer; null when it cannot tell and the full page must be read.</summary>
    internal static async Task<(int Unlocked, int Total, bool Private)?> SteamCountAsync(string appId, string? steamId, string? apiKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(apiKey) || steamId is null) return null;
        var url = "https://api.steampowered.com/ISteamUserStats/GetPlayerAchievements/v1/" +
                  $"?appid={Uri.EscapeDataString(appId)}&steamid={Uri.EscapeDataString(steamId)}&key={Uri.EscapeDataString(apiKey.Trim())}";
        using var response = await LibraryService.Web.GetAsync(url, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.BadRequest) return (0, 0, false); // a game without stats
        if (!response.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        if (!doc.RootElement.TryGetProperty("playerstats", out var stats)) return null;
        if (stats.TryGetProperty("achievements", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            int total = 0, done = 0;
            foreach (var a in list.EnumerateArray())
            {
                total++;
                if (a.TryGetProperty("achieved", out var v) && v.TryGetInt32(out var n) && n == 1) done++;
            }
            return (done, total, false);
        }
        var error = stats.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() ?? "" : "";
        if (error.Contains("not public", StringComparison.OrdinalIgnoreCase)) return (0, 0, true);
        if (error.Contains("no stats", StringComparison.OrdinalIgnoreCase)) return (0, 0, false);
        return null;
    }

    /// <summary>The achievement count of the chosen game, read on demand (the scan of the whole library may not have reached it yet).</summary>
    private async Task EnsureAchCountAsync(GameCard card)
    {
        if (card.Game.Source is not ("Steam" or "Epic")) { card.SetAchievementsUnavailable(); return; }
        var known = Summaries();
        if (known.TryGetValue(card.Key, out var s))
        {
            card.SetAchievements(s.Unlocked, s.Total);
            if (DateTime.UtcNow - s.At < TimeSpan.FromDays(7)) return;
        }
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            if (card.Game.Source == "Steam")
            {
                if (await SteamCountAsync(card.Game.Id, SteamId(), App.Settings.SteamWebApiKey, limit.Token) is { } quick)
                {
                    if (quick.Private) { if (!known.ContainsKey(card.Key)) card.SetAchievementsUnavailable("Perfil privado"); return; }
                    Summaries()[card.Key] = new AchCount(quick.Unlocked, quick.Total, DateTime.UtcNow);
                    card.SetAchievements(quick.Unlocked, quick.Total);
                    SaveSummaries();
                    return;
                }
                Remember(card, await SteamAchievements.FetchAsync(LibraryService.Web, card.Game, SteamId(), App.Settings.SteamWebApiKey, limit.Token));
            }
            else
            {
                var epic = await _library.FreshEpicTokensAsync();
                Remember(card, await new EpicAchievementsClient(LibraryService.Web).FetchAsync(epic, card.Game.CatalogNamespace, "pt-BR", limit.Token));
            }
            SaveSummaries();
            if (card.AchCard.Length == 0) card.SetAchievementsUnavailable();
        }
        catch (Exception)
        {
            if (card.AchCard.Length == 0) card.SetAchievementsUnavailable();
        }
    }

    internal static string AchSummaryFile => Path.Combine(SettingsStore.DefaultDirectory, "cache", "ach-summary.json");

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
            using var gate = new SemaphoreSlim(3);

            _sortTimer.Tick -= OnSortTick;
            _sortTimer.Tick += OnSortTick;
            _sortTimer.Start();

            await Task.WhenAll(todo.Select(async card =>
            {
                await gate.WaitAsync();
                try
                {
                    if (cts.IsCancellationRequested || blocked >= 8) return;
                    await Task.Delay(80, cts.Token);
                    while (_achBusy > 0 && !cts.IsCancellationRequested) await Task.Delay(300, cts.Token); // the page you opened goes first
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
                    limit.CancelAfter(TimeSpan.FromSeconds(20));
                    try
                    {
                        if (card.Game.Source == "Steam")
                        {
                            // light answer first (a few hundred bytes); the full page only when the key is missing or Steam did not say
                            if (await SteamCountAsync(card.Game.Id, steamId, App.Settings.SteamWebApiKey, limit.Token) is { } quick)
                            {
                                blocked = quick.Private ? blocked + 1 : 0;
                                if (quick.Private) return;
                                Summaries()[card.Key] = new AchCount(quick.Unlocked, quick.Total, DateTime.UtcNow);
                                card.SetAchievements(quick.Unlocked, quick.Total);
                                return;
                            }
                            var set = await SteamAchievements.FetchAsync(LibraryService.Web, card.Game, steamId, App.Settings.SteamWebApiKey, limit.Token);
                            blocked = set.Problem is "private" or "noid" ? blocked + 1 : 0;
                            Remember(card, set);
                        }
                        else Remember(card, await epicClient.FetchAsync(epic, card.Game.CatalogNamespace, "pt-BR", limit.Token));
                    }
                    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or EpicSignInException or JsonException) { if (cts.IsCancellationRequested) return; }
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

        // 1) the list of the last visit, at once (and it is refreshed below when it is older than 10 minutes)
        var disk = LoadAchDisk(key);
        if (disk is { } saved)
        {
            ShowAchSet(saved.Set);
            if (DateTime.UtcNow - saved.At < TimeSpan.FromMinutes(10)) { _achCache[key] = (saved.At, saved.Set); return; }
        }
        else
        {
            AchSummary.Text = "Carregando conquistas…";
            AchBar.Visibility = Visibility.Collapsed;
            AchFilters.Visibility = Visibility.Collapsed;
            AchScroll.Visibility = Visibility.Collapsed;
            AchList.Children.Clear();
        }

        // 2) the new one, with a time limit (the shared web client waits up to 30 minutes, which looked like the page was frozen)
        AchievementSet set;
        _achBusy++;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
            limit.CancelAfter(TimeSpan.FromSeconds(25));
            var game = card.Game;
            try
            {
                if (game.Source == "Steam")
                    set = await SteamAchievements.FetchAsync(LibraryService.Web, game, SteamId(), App.Settings.SteamWebApiKey, limit.Token);
                else if (game.Source == "Epic")
                {
                    var tokens = await _library.FreshEpicTokensAsync();
                    set = await new EpicAchievementsClient(LibraryService.Web).FetchAsync(tokens, game.CatalogNamespace, "pt-BR", limit.Token);
                }
                else set = AchievementSet.Failed("source");
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or EpicSignInException or OperationCanceledException)
            {
                set = AchievementSet.Failed("fetch");
            }
        }
        finally { _achBusy--; }
        if (cts.IsCancellationRequested) return;

        if (set.Problem is null or "noprogress" or "none") _achCache[key] = (DateTime.UtcNow, set);
        Remember(card, set);
        if (disk is not null && set.Problem is "fetch" or "private") return; // keep the saved list on screen when the refresh failed
        SaveAchDisk(key, set);
        if (disk is { } before && SetSignature(before.Set) == SetSignature(set) && before.Set.Items.Count == set.Items.Count) return; // nothing changed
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
        var shown = items.Take(AchLimit).ToList();
        var token = ++_renderToken;
        // The first rows appear at once; the rest are added in small batches so the page never freezes on a game with hundreds
        foreach (var a in shown.Take(24)) AchList.Children.Add(AchRow(a, hasState));
        if (shown.Count > 24) _ = AddRowsAsync(shown, 24, hasState, items.Count, token);
        else if (items.Count > AchLimit) AchList.Children.Add(Note($"Mostrando {AchLimit} de {items.Count} conquistas."));
    }

    private async Task AddRowsAsync(List<Achievement> shown, int from, bool hasState, int total, int token)
    {
        for (var i = from; i < shown.Count; i += 20)
        {
            await Dispatcher.Yield(DispatcherPriority.Background);
            if (token != _renderToken) return;
            foreach (var a in shown.Skip(i).Take(20)) AchList.Children.Add(AchRow(a, hasState));
        }
        if (token == _renderToken && total > AchLimit) AchList.Children.Add(Note($"Mostrando {AchLimit} de {total} conquistas."));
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

    // Steam serves the same icon from several addresses; when one does not answer, the others are tried, and once more a moment later
    private static IEnumerable<string> IconUrls(string url)
    {
        yield return url;
        const string marker = "/steamcommunity/public/images/apps/";
        var at = url.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (at < 0) yield break;
        var path = url[at..];
        foreach (var host in new[] { "https://cdn.cloudflare.steamstatic.com", "https://cdn.akamai.steamstatic.com", "https://media.steampowered.com" })
            if (!url.StartsWith(host, StringComparison.OrdinalIgnoreCase)) yield return host + path;
    }

    private static async Task SetAchIconAsync(Image target, string url)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            foreach (var candidate in IconUrls(url))
                if (await StorePictures.FetchAsync(candidate, 104) is { } image) { target.Source = image; return; }
            await Task.Delay(1200);
        }
    }
}
