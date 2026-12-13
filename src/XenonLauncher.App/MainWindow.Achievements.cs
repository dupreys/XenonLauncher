using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using XenonLauncher.Core.Epic;
using XenonLauncher.Core.GameAchievements;

namespace XenonLauncher.App;

// Full-screen "Conquistas" page (trophy in the dock): the games of Steam and Epic with their progress, the latest unlocks across them,
// and, on A, the achievements of one game (newest first). B goes back from a game to the list. The counts are shared with the desktop mode
// (cache/ach-summary.json) and the lists of the games opened are kept on disk (cache/ach).
public partial class MainWindow
{
    private Dictionary<string, DesktopWindow.AchCount>? _achSum;
    private GameCard? _achGame;
    private CancellationTokenSource? _achViewCts, _achScanCts;
    private bool _achScanning;
    private readonly Dictionary<string, (TextBlock Text, ProgressBar Bar)> _achRows = new();

    private Dictionary<string, DesktopWindow.AchCount> AchSummaries()
    {
        if (_achSum is not null) return _achSum;
        try { _achSum = File.Exists(DesktopWindow.AchSummaryFile) ? JsonSerializer.Deserialize<Dictionary<string, DesktopWindow.AchCount>>(File.ReadAllText(DesktopWindow.AchSummaryFile)) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return _achSum ??= new();
    }

    private void SetAchSummary(string key, DesktopWindow.AchCount value) { var all = AchSummaries(); lock (all) all[key] = value; QueueHomePanels(); }

    private void SaveAchSummaries()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DesktopWindow.AchSummaryFile)!);
            var all = AchSummaries();
            string json;
            lock (all) json = JsonSerializer.Serialize(all);
            File.WriteAllText(DesktopWindow.AchSummaryFile, json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private Dictionary<string, DesktopWindow.AchCount> SnapshotAch() { var all = AchSummaries(); lock (all) return new(all); }

    private static int PlayMinutes(GameCard card) => App.Settings.PlayRecords.TryGetValue(card.Key, out var record) ? record.Minutes : 0;

    private IEnumerable<GameCard> AchievementGames() => _all.Where(c => c.Game.Source is "Steam" or "Epic" && !c.Game.NotInstalled);

    // ---- Entering the page -------------------------------------------------------------------------------------------

    private void ShowAchievementsPage()
    {
        _achViewCts?.Cancel();
        _achGame = null;
        BuildAchList();
        _ = ScanAchievementsAsync();
    }

    private void FocusFirstAch()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_page != "Achievements") return;
            AchScroll.ScrollToVerticalOffset(0);
            (FirstButton(AchContent) as UIElement ?? NavAch).Focus();
            AchScroll.ScrollToVerticalOffset(0);
        }), DispatcherPriority.Loaded);
    }

    /// <summary>B inside a game goes back to the list; true when it did.</summary>
    private bool AchBack()
    {
        if (_page != "Achievements" || _achGame is null) return false;
        var back = _achGame;
        _achViewCts?.Cancel();
        _achGame = null;
        BuildAchList();
        // the list is back with the focus on the game that was open
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_page != "Achievements") return;
            var row = AchContent.Children.OfType<FrameworkElement>().Concat(AchContent.Children.OfType<Panel>().SelectMany(p => p.Children.OfType<FrameworkElement>()))
                .OfType<Button>().FirstOrDefault(b => ReferenceEquals(b.Tag, back));
            (row ?? FirstButton(AchContent) as UIElement ?? NavAch).Focus();
        }), DispatcherPriority.Loaded);
        return true;
    }

    // ---- The list ---------------------------------------------------------------------------------------------------------

    private void BuildAchList()
    {
        AchContent.Children.Clear();
        _achRows.Clear();
        var known = SnapshotAch();
        var games = AchievementGames().ToList();
        foreach (var c in games) if (known.TryGetValue(c.Key, out var s)) c.SetAchievements(s.Unlocked, s.Total);

        AchContent.Children.Add(new TextBlock { Text = "A abre as conquistas do jogo  ·  B volta  ·  LB / RB trocam de página", FontSize = 17, Foreground = (Brush)FindResource("TextMuted"), Margin = new Thickness(2, 0, 0, 0) });

        // totals over all the games that are known to have achievements
        var counted = games.Where(c => known.TryGetValue(c.Key, out var k) && k.Total > 0).Select(c => known[c.Key]).ToList();
        if (counted.Count > 0)
        {
            var unlockedAll = counted.Sum(k => k.Unlocked);
            var totalAll = counted.Sum(k => k.Total);
            var completed = counted.Count(k => k.Unlocked >= k.Total);
            var percent = totalAll == 0 ? 0 : unlockedAll * 100 / totalAll;
            var summary = new UniformGrid { Columns = 4, Margin = new Thickness(0, 14, 0, 6) };
            void Tile(string value, string label)
            {
                var box = new StackPanel();
                box.Children.Add(new TextBlock { Text = value, FontSize = 40, FontWeight = FontWeights.Bold, Foreground = (Brush)FindResource("Text") });
                box.Children.Add(new TextBlock { Text = XenonLauncher.Core.AppTexts.T(label), FontSize = 17, Foreground = (Brush)FindResource("TextMuted") });
                summary.Children.Add(new Border { Child = box, Padding = new Thickness(22, 14, 22, 14), Margin = new Thickness(0, 0, 12, 0), CornerRadius = new CornerRadius(18), Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)) });
            }
            Tile($"{unlockedAll:N0}", "conquistas desbloqueadas");
            Tile($"{percent}%", "concluído no total");
            Tile(completed.ToString(), completed == 1 ? "jogo 100% completo" : "jogos 100% completos");
            Tile(counted.Count.ToString(), counted.Count == 1 ? "jogo com conquistas" : "jogos com conquistas");
            AchContent.Children.Add(summary);
        }

        // latest unlocks (from the lists kept on disk)
        var recent = new List<(GameCard Card, Achievement Item)>();
        var lastOf = new Dictionary<string, DateTimeOffset>();
        foreach (var c in games.Where(c => known.TryGetValue(c.Key, out var s) && s.Unlocked > 0))
        {
            if (DesktopWindow.LoadAchDisk(c.Key) is not { } disk) continue;
            foreach (var a in disk.Set.Items.Where(a => a.Unlocked && a.UnlockedAt is not null))
            {
                recent.Add((c, a));
                if (!lastOf.TryGetValue(c.Key, out var last) || a.UnlockedAt > last) lastOf[c.Key] = a.UnlockedAt!.Value;
            }
        }
        var latest = recent.OrderByDescending(r => r.Item.UnlockedAt).Take(6).ToList();
        if (latest.Count > 0)
        {
            AchContent.Children.Add(StoreSection("Desbloqueadas recentemente"));
            foreach (var (card, item) in latest)
            {
                var row = BuildAchievementRow(item, true);
                if (row.Content is Grid g && g.Children.OfType<StackPanel>().FirstOrDefault() is { } text)
                    text.Children.Insert(1, new TextBlock { Text = card.Name, FontSize = 15, Foreground = (Brush)FindResource("Ring"), TextTrimming = TextTrimming.CharacterEllipsis });
                var target = card;
                row.Click += (_, _) => OpenAchGame(target);
                AchContent.Children.Add(row);
            }
        }

        // the games: with a recent unlock first, then the most unlocked, then the most played; the ones known to have none are left out
        var list = games.Where(c => !(known.TryGetValue(c.Key, out var s) && s.Total == 0))
            .OrderByDescending(c => lastOf.TryGetValue(c.Key, out var l) ? l : DateTimeOffset.MinValue)
            .ThenByDescending(c => known.TryGetValue(c.Key, out var s) ? s.Unlocked : -1)
            .ThenByDescending(c => known.TryGetValue(c.Key, out var s) ? s.Total : -1)
            .ThenByDescending(PlayMinutes).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        AchContent.Children.Add(StoreSection(list.Count == 1 ? "1 jogo" : $"{list.Count} jogos"));
        if (list.Count == 0)
        {
            AchContent.Children.Add(StoreNote(games.Count == 0 ? "Conquistas aparecem para os jogos instalados da Steam e da Epic." : "Nenhum dos seus jogos tem conquistas."));
        }
        else
        {
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
            foreach (var card in list) grid.Children.Add(MakeAchGameRow(card));
            AchContent.Children.Add(grid);
        }
        AchContent.Children.Add(new Border { Height = 24 });
        Translator.Refresh(AchContent);
        FocusFirstAch();
    }

    private static string AchProgressText(DesktopWindow.AchCount? s) =>
        s is null ? "Lendo conquistas…" : s.Total == 0 ? "Sem conquistas" : $"{s.Unlocked} de {s.Total} conquistas · {(int)Math.Round(100.0 * s.Unlocked / s.Total)}%";

    private Button MakeAchGameRow(GameCard card)
    {
        AchievementSummaryFor(card, out var summary);
        var cover = new Image { Stretch = Stretch.UniformToFill };
        BindCover(cover, card);
        var thumb = new Border { Width = 56, Height = 78, CornerRadius = new CornerRadius(8), ClipToBounds = true, Background = (Brush)FindResource("SurfaceHi"), Child = cover, VerticalAlignment = VerticalAlignment.Center };

        var progress = new TextBlock { Text = AchProgressText(summary), FontSize = 16, Foreground = (Brush)FindResource("TextMuted") };
        var bar = new ProgressBar { Style = (Style)FindResource("SlimBar"), Margin = new Thickness(0, 8, 0, 0), Maximum = 1, Value = summary is { Total: > 0 } ? (double)summary.Unlocked / summary.Total : 0, Visibility = summary is { Total: > 0 } ? Visibility.Visible : Visibility.Collapsed };
        var text = new StackPanel { Margin = new Thickness(18, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = card.Name, FontSize = 21, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = card.Game.Source == "Epic" ? "Epic Games Store" : "Steam", FontSize = 14, Foreground = (Brush)FindResource("TextMuted"), Margin = new Thickness(0, 1, 0, 3) });
        text.Children.Add(progress);
        text.Children.Add(bar);
        _achRows[card.Key] = (progress, bar);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(thumb);
        Grid.SetColumn(text, 1); grid.Children.Add(text);

        var button = new Button { Style = (Style)FindResource("ListRow"), Content = grid, Tag = card, Margin = new Thickness(0, 0, 14, 14), HorizontalAlignment = HorizontalAlignment.Stretch };
        System.Windows.Automation.AutomationProperties.SetName(button, card.Name);
        button.Click += (_, _) => OpenAchGame(card);
        return button;
    }

    private void AchievementSummaryFor(GameCard card, out DesktopWindow.AchCount? summary)
    {
        summary = SnapshotAch().TryGetValue(card.Key, out var s) ? s : null;
    }

    private static void BindCover(Image image, GameCard card)
    {
        image.Source = card.Cover ?? card.Thumb;
        if (image.Source is not null) return;
        card.EnsureCoverLoaded();
        PropertyChangedEventHandler? handler = null;
        handler = (_, e) =>
        {
            if (e.PropertyName is not ("Cover" or "Thumb")) return;
            if ((card.Cover ?? card.Thumb) is { } source) { image.Source = source; card.PropertyChanged -= handler; }
        };
        card.PropertyChanged += handler;
        image.Unloaded += (_, _) => card.PropertyChanged -= handler;
    }

    /// <summary>A number arrived while the page is open: the row of the game changes in place (the list never jumps under the controller).</summary>
    private void UpdateAchRow(GameCard card)
    {
        if (!_achRows.TryGetValue(card.Key, out var row) || !SnapshotAch().TryGetValue(card.Key, out var s)) return;
        row.Text.Text = AchProgressText(s);
        Translator.Refresh(row.Text);
        row.Bar.Visibility = s.Total > 0 ? Visibility.Visible : Visibility.Collapsed;
        row.Bar.Value = s.Total > 0 ? (double)s.Unlocked / s.Total : 0;
    }

    // ---- Counts of every game, read in the background ------------------------------------------------------------------

    private async Task ScanAchievementsAsync()
    {
        if (_achScanning) return;
        _achScanning = true;
        var cts = _achScanCts = new CancellationTokenSource();
        try
        {
            var known = SnapshotAch();
            var todo = AchievementGames()
                .Where(c => !known.TryGetValue(c.Key, out var s) || DateTime.UtcNow - s.At > TimeSpan.FromDays(s.Total > 0 ? 7 : 30))
                .OrderBy(c => c.Game.Source == "Steam" ? 0 : 1).ThenByDescending(PlayMinutes).ToList();
            if (todo.Count == 0) return;

            EpicTokens? epic = null;
            if (todo.Any(c => c.Game.Source == "Epic")) { try { epic = await _library.FreshEpicTokensAsync(); } catch (Exception) { } }
            var steamId = _profile.SteamId;
            var epicClient = new EpicAchievementsClient(LibraryService.Web);
            var blocked = 0; // answers in a row saying the profile is private: stop asking instead of hammering Steam
            var done = 0;
            using var gate = new SemaphoreSlim(3);

            await Task.WhenAll(todo.Select(async card =>
            {
                await gate.WaitAsync();
                try
                {
                    if (cts.IsCancellationRequested || blocked >= 8) return;
                    await Task.Delay(80, cts.Token);
                    while (_achGame is not null && !cts.IsCancellationRequested) await Task.Delay(400, cts.Token); // the game you opened goes first
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
                    limit.CancelAfter(TimeSpan.FromSeconds(20));
                    try
                    {
                        AchievementSet? set = null;
                        if (card.Game.Source == "Steam")
                        {
                            if (await DesktopWindow.SteamCountAsync(card.Game.Id, steamId, App.Settings.SteamWebApiKey, limit.Token) is { } quick)
                            {
                                blocked = quick.Private ? blocked + 1 : 0;
                                if (quick.Private) return;
                                SetAchSummary(card.Key, new DesktopWindow.AchCount(quick.Unlocked, quick.Total, DateTime.UtcNow));
                                Dispatcher.Invoke(() => { card.SetAchievements(quick.Unlocked, quick.Total); UpdateAchRow(card); });
                                return;
                            }
                            set = await SteamAchievements.FetchAsync(LibraryService.Web, card.Game, steamId, App.Settings.SteamWebApiKey, limit.Token);
                            blocked = set.Problem is "private" or "noid" ? blocked + 1 : 0;
                        }
                        else set = await epicClient.FetchAsync(epic, card.Game.CatalogNamespace, "pt-BR", limit.Token);
                        RememberAch(card, set);
                    }
                    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or EpicSignInException or JsonException) { if (cts.IsCancellationRequested) return; }
                }
                catch (OperationCanceledException) { }
                finally
                {
                    if (Interlocked.Increment(ref done) % 25 == 0) SaveAchSummaries();
                    gate.Release();
                }
            }));
        }
        finally
        {
            _achScanning = false;
            SaveAchSummaries();
        }
    }

    /// <summary>The achievement count of the game whose page is open, read on demand.</summary>
    private async Task EnsureAchCountAsync(GameCard card)
    {
        if (card.Game.Source is not ("Steam" or "Epic")) { card.SetAchievementsUnavailable(); return; }
        var known = SnapshotAch();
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
                if (await DesktopWindow.SteamCountAsync(card.Game.Id, _profile.SteamId, App.Settings.SteamWebApiKey, limit.Token) is { } quick)
                {
                    if (quick.Private) { if (!known.ContainsKey(card.Key)) card.SetAchievementsUnavailable("Perfil privado"); return; }
                    SetAchSummary(card.Key, new DesktopWindow.AchCount(quick.Unlocked, quick.Total, DateTime.UtcNow));
                    card.SetAchievements(quick.Unlocked, quick.Total);
                    return;
                }
                RememberAch(card, await SteamAchievements.FetchAsync(LibraryService.Web, card.Game, _profile.SteamId, App.Settings.SteamWebApiKey, limit.Token));
            }
            else
            {
                var epic = await _library.FreshEpicTokensAsync();
                RememberAch(card, await new EpicAchievementsClient(LibraryService.Web).FetchAsync(epic, card.Game.CatalogNamespace, "pt-BR", limit.Token));
            }
            if (card.AchCard.Length == 0) card.SetAchievementsUnavailable();
        }
        catch (Exception)
        {
            if (card.AchCard.Length == 0) card.SetAchievementsUnavailable();
        }
    }

    private void RememberAch(GameCard card, AchievementSet set)
    {
        if (set.Problem is not (null or "noprogress" or "none")) return;
        var unlocked = set.Problem == "noprogress" ? 0 : set.UnlockedCount;
        SetAchSummary(card.Key, new DesktopWindow.AchCount(unlocked, set.Items.Count, DateTime.UtcNow));
        DesktopWindow.SaveAchDisk(card.Key, set);
        Dispatcher.Invoke(() => { card.SetAchievements(unlocked, set.Items.Count); UpdateAchRow(card); });
    }

    // ---- One game ---------------------------------------------------------------------------------------------------------

    private void OpenAchGame(GameCard card)
    {
        _achGame = card;
        _achViewCts?.Cancel();
        var cts = _achViewCts = new CancellationTokenSource();
        _ = LoadAchGameAsync(card, cts.Token);
    }

    private async Task LoadAchGameAsync(GameCard card, CancellationToken ct)
    {
        var key = card.Key;
        AchContent.Children.Clear();
        _achRows.Clear();
        AchContent.Children.Add(new TextBlock { Text = card.Name, FontSize = 34, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(2, 0, 0, 2) });
        var summary = new TextBlock { Text = "Carregando conquistas…", FontSize = 22, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 6, 0, 0) };
        var bar = new ProgressBar { Style = (Style)FindResource("SlimBar"), Margin = new Thickness(2, 10, 0, 10), Maximum = 1, Visibility = Visibility.Collapsed, MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left };
        var rows = new StackPanel();
        AchContent.Children.Add(summary);
        AchContent.Children.Add(bar);
        AchContent.Children.Add(rows);
        Translator.Refresh(AchContent);
        AchScroll.ScrollToVerticalOffset(0);
        var back = new Button { Style = (Style)FindResource("ToolButton"), Content = "Voltar à lista", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 14) };
        back.Click += (_, _) => AchBack();
        AchContent.Children.Insert(1, back);
        Translator.Refresh(back);
        Dispatcher.BeginInvoke(new Action(() => { if (_achGame == card) back.Focus(); }), DispatcherPriority.Loaded);

        string? shown = null;
        void Render(AchievementSet set)
        {
            if (ct.IsCancellationRequested || _achGame != card) return;
            var sig = set.Items.Count + ":" + set.UnlockedCount + ":" + set.Problem;
            if (sig == shown) return;
            shown = sig;
            rows.Children.Clear();
            if (set.Items.Count == 0)
            {
                bar.Visibility = Visibility.Collapsed;
                summary.Text = AchievementProblemText(set.Problem) ?? "Sem conquistas para mostrar.";
                Translator.Refresh(summary);
                return;
            }
            var showState = set.Problem != "noprogress";
            if (showState)
            {
                bar.Visibility = Visibility.Visible;
                bar.Value = (double)set.UnlockedCount / set.Items.Count;
                summary.Text = $"{set.UnlockedCount} de {set.Items.Count} conquistas · {(int)Math.Round(100.0 * set.UnlockedCount / set.Items.Count)}%";
            }
            else
            {
                bar.Visibility = Visibility.Collapsed;
                summary.Text = $"{set.Items.Count} conquistas. A Epic não liberou o seu progresso agora, então só a lista aparece.";
            }
            // unlocked first (newest first), then the locked ones
            var ordered = set.Items.OrderByDescending(a => a.Unlocked).ThenByDescending(a => a.UnlockedAt ?? DateTimeOffset.MinValue).Take(300);
            foreach (var a in ordered) rows.Children.Add(BuildAchievementRow(a, showState));
            Translator.Refresh(AchContent);
        }

        // what was read last time at once, the fresh list when it arrives
        if (DesktopWindow.LoadAchDisk(key) is { } disk) Render(disk.Set);
        if (_achCache.TryGetValue(key, out var cached) && DateTime.UtcNow - cached.At < TimeSpan.FromMinutes(30)) { Render(cached.Set); return; }

        var game = card.Game;
        AchievementSet fresh;
        try
        {
            if (game.Source == "Steam") fresh = await SteamAchievements.FetchAsync(LibraryService.Web, game, _profile.SteamId, App.Settings.SteamWebApiKey, ct);
            else
            {
                var tokens = await _library.FreshEpicTokensAsync();
                fresh = await new EpicAchievementsClient(LibraryService.Web).FetchAsync(tokens, game.CatalogNamespace, "pt-BR", ct);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or EpicSignInException or OperationCanceledException)
        {
            if (ct.IsCancellationRequested) return;
            fresh = AchievementSet.Failed("fetch");
        }
        if (ct.IsCancellationRequested) return;
        if (fresh.Problem is null or "noprogress" or "none") { _achCache[key] = (DateTime.UtcNow, fresh); RememberAch(card, fresh); }
        if (fresh.Items.Count == 0 && shown is not null) return; // a failure keeps what the disk had
        Render(fresh);
    }
}
