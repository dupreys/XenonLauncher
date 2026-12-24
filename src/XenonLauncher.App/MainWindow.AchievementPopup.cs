using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using XenonLauncher.Core;
using XenonLauncher.Core.Epic;
using XenonLauncher.Core.GameAchievements;

namespace XenonLauncher.App;

// Pop-up over the game when an achievement is unlocked (Steam and Epic games, and emulated games through RetroAchievements). While a game runs, its achievements are read now and then
// (the light Steam count every 30 s when there is a Web API key, the full list about once a minute otherwise and for Epic); when the
// number of unlocked ones grows, the new ones are found by comparing with the list read when the game started.
public partial class MainWindow
{
    private sealed class AchWatch
    {
        public HashSet<string>? Known;
        public int Count;
        public bool Busy;
        public DateTime LastFull = DateTime.MinValue;
        public DateTime LastTick = DateTime.MinValue;
    }

    private readonly DispatcherTimer _achTimer = new() { Interval = TimeSpan.FromSeconds(10) }; // emulated games are read every ~10 s; Steam and Epic keep their own, slower pace (CheckAchievementsAsync)
    private readonly Dictionary<string, AchWatch> _achWatch = new();
    private readonly Queue<AchievementToast> _toasts = new();
    private bool _toastShowing;

    private static readonly (string Id, string Name)[] PopupPositions =
    {
        ("bottom", "Embaixo, ao centro"), ("top", "Em cima, ao centro"), ("bottom-right", "Canto inferior direito"),
        ("bottom-left", "Canto inferior esquerdo"), ("top-right", "Canto superior direito"), ("top-left", "Canto superior esquerdo"),
    };

    private static string AchId(Achievement a) => string.IsNullOrEmpty(a.Id) ? a.Name : a.Id;

    private void InitAchievementWatch()
    {
        _achTimer.Tick += (_, _) => _ = AchievementTickAsync();
        _achTimer.Start();
    }

    private async Task AchievementTickAsync()
    {
        try
        {
            if (!Cfg.AchievementPopups) { _achWatch.Clear(); return; }
            var live = _runs.Values.Where(r => !r.IsApp && r.Running && !r.Suspended && !r.Stopping && r.Card.Game.Source is "Steam" or "Epic" or "Emulator" && !string.IsNullOrEmpty(r.Card.Game.Id)).ToList();
            foreach (var key in _achWatch.Keys.Where(k => !_runs.ContainsKey(k)).ToList()) _achWatch.Remove(key); // the game is closed: its next run starts a new baseline
            foreach (var run in live)
            {
                if (!_achWatch.TryGetValue(run.Card.Key, out var watch)) _achWatch[run.Card.Key] = watch = new AchWatch();
                if (watch.Busy) continue;
                watch.Busy = true;
                try { await CheckAchievementsAsync(run.Card, watch); }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or EpicSignInException or OperationCanceledException or System.Text.Json.JsonException) { }
                finally { watch.Busy = false; }
            }
        }
        catch (Exception) { }
    }

    private async Task CheckAchievementsAsync(GameCard card, AchWatch watch)
    {
        var game = card.Game;
        if (game.Source != "Emulator")
        {
            if (DateTime.UtcNow - watch.LastTick < TimeSpan.FromSeconds(28)) return; // the timer runs more often than Steam and Epic need
            watch.LastTick = DateTime.UtcNow;
        }
        var key = App.Settings.SteamWebApiKey;
        var steamId = _profile.SteamId;
        var needFull = watch.Known is null;

        if (!needFull)
        {
            if (game.Source == "Steam" && !string.IsNullOrWhiteSpace(key) && steamId is not null)
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                var quick = await DesktopWindow.SteamCountAsync(game.Id, steamId, key, limit.Token);
                if (quick is { Private: false } q) needFull = q.Unlocked > watch.Count;
                else needFull = DateTime.UtcNow - watch.LastFull > TimeSpan.FromSeconds(55);
            }
            else needFull = DateTime.UtcNow - watch.LastFull > TimeSpan.FromSeconds(game.Source == "Emulator" ? 8 : 55);
        }
        if (!needFull) return;
        watch.LastFull = DateTime.UtcNow;

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        AchievementSet set;
        if (game.Source == "Steam") set = await SteamAchievements.FetchAsync(LibraryService.Web, game, steamId, key, cts.Token);
        else if (game.Source == "Emulator") set = await XenonLauncher.Core.Emulation.RetroAchievements.FetchAsync(LibraryService.Web, game, App.Settings.RetroAchievementsUser, App.Settings.RetroAchievementsKey, cts.Token);
        else
        {
            var tokens = await _library.FreshEpicTokensAsync();
            set = await new EpicAchievementsClient(LibraryService.Web).FetchAsync(tokens, game.CatalogNamespace, "pt-BR", cts.Token);
        }
        if (set.Problem is not null || set.Items.Count == 0) return; // no list or no progress to compare

        if (watch.Known is null)
        {
            watch.Known = set.Items.Where(a => a.Unlocked).Select(AchId).ToHashSet();
            watch.Count = set.UnlockedCount;
            return;
        }

        var fresh = set.Items.Where(a => a.Unlocked && !watch.Known.Contains(AchId(a))).OrderBy(a => a.UnlockedAt ?? DateTimeOffset.MaxValue).ToList();
        watch.Count = set.UnlockedCount;
        if (fresh.Count == 0) return;
        foreach (var a in fresh) watch.Known.Add(AchId(a));
        RememberAch(card, set); // the Conquistas page and the summaries are up to date

        var unlocked = 0;
        foreach (var a in set.Items.Where(a => a.Unlocked && !fresh.Contains(a))) unlocked++;
        foreach (var a in fresh)
        {
            unlocked++;
            var icon = await FetchPictureAsync(a.IconUrl, 168);
            _toasts.Enqueue(new AchievementToast(a.Name, a.Description, icon, card.Name, a.RarityPercent, unlocked, set.Items.Count));
        }
        ShowNextToast();
    }

    private void ShowNextToast()
    {
        if (_toastShowing || _toasts.Count == 0) return;
        _toastShowing = true;
        var toast = _toasts.Dequeue();
        var popup = new AchievementPopup(toast, Cfg.AchievementPopupPos, _toasts.Count);
        popup.Run(6, () => { _toastShowing = false; Dispatcher.BeginInvoke(new Action(ShowNextToast), DispatcherPriority.Background); });
    }

    /// <summary>"Testar pop-up" in the settings: shows how it will look.</summary>
    private void TestAchievementPopup()
    {
        _toasts.Enqueue(new AchievementToast("Primeira conquista", "Assim o aviso aparece por cima do jogo quando você desbloqueia uma conquista.", null, "XenonLauncher", 12.5, 5, 20));
        ShowNextToast();
    }
}
