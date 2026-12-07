using XenonLauncher.Core;

namespace XenonLauncher.App;

/// <summary>Records what a play session leaves behind: the game's minutes, its last-played time and one entry for the statistics.</summary>
public static class PlayLog
{
    public static void Finish(GameCard card, DateTime startedUtc)
    {
        var minutes = (int)Math.Round((DateTime.UtcNow - startedUtc).TotalMinutes);
        if (minutes <= 0) return;
        var records = App.Settings.PlayRecords;
        if (!records.TryGetValue(card.Key, out var record)) records[card.Key] = record = new PlayRecord();
        record.Minutes += minutes;
        record.LastPlayed = DateTimeOffset.Now;
        PlayHistory.Add(App.Settings.PlaySessions, card.Key, card.Name, new DateTimeOffset(startedUtc, TimeSpan.Zero), minutes);
        App.Store.Save(App.Settings);
    }

    /// <summary>Data for the screens: the library's names and the launcher's own totals.</summary>
    public static PlayStatsData Stats(IEnumerable<GameCard> cards)
    {
        var names = new Dictionary<string, string>();
        foreach (var c in cards) names[c.Key] = c.Name;
        var totals = App.Settings.PlayRecords.Where(r => r.Value.Minutes > 0).ToDictionary(r => r.Key, r => r.Value.Minutes);
        return PlayStats.Build(App.Settings.PlaySessions, totals, names, DateTime.Now);
    }
}
