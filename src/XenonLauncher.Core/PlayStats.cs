namespace XenonLauncher.Core;

/// <summary>Numbers for the statistics screens, worked out from the launcher's own records (pure, so it is testable).</summary>
public sealed record PlayStatsData(
    IReadOnlyList<(DateTime Day, int Minutes)> Days,
    IReadOnlyList<(DateTime WeekStart, int Minutes)> Weeks,
    IReadOnlyList<(string Key, string Name, int Minutes)> MostPlayed,
    int ThisWeek, int LastWeek, int TotalMinutes, int Sessions, int LongestSessionMinutes)
{
    public bool IsEmpty => TotalMinutes == 0 && Sessions == 0;
}

public static class PlayStats
{
    /// <summary>Monday of the week that contains <paramref name="date"/>.</summary>
    public static DateTime WeekStart(DateTime date)
    {
        var d = date.Date;
        return d.AddDays(-(((int)d.DayOfWeek + 6) % 7));
    }

    /// <param name="totals">Minutes per game the launcher recorded since the beginning (key -> minutes).</param>
    /// <param name="names">Display name per game key (from the library); missing keys fall back to the name saved in the sessions.</param>
    public static PlayStatsData Build(IReadOnlyList<PlaySession> sessions, IReadOnlyDictionary<string, int> totals, IReadOnlyDictionary<string, string> names,
                                      DateTime today, int dayCount = 7, int weekCount = 8, int top = 10)
    {
        var perDay = PlayHistory.MinutesPerDay(sessions, today, dayCount);
        var days = Enumerable.Range(0, dayCount).Select(i => (today.Date.AddDays(-(dayCount - 1 - i)), perDay[i])).ToList();

        var thisWeek = WeekStart(today);
        var weeks = new List<(DateTime, int)>();
        for (var i = weekCount - 1; i >= 0; i--)
        {
            var start = thisWeek.AddDays(-7 * i);
            var minutes = sessions.Where(s => { var d = s.Start.ToLocalTime().Date; return d >= start && d < start.AddDays(7); }).Sum(s => s.Minutes);
            weeks.Add((start, minutes));
        }

        var fallback = sessions.GroupBy(s => s.Key).ToDictionary(g => g.Key, g => g.OrderBy(s => s.Start).Last().Name);
        var merged = new Dictionary<string, int>(totals);
        // Games with sessions but no total yet (older records) still count what the sessions say.
        foreach (var t in PlayHistory.TotalsByGame(sessions))
            if (!merged.ContainsKey(t.Key) || merged[t.Key] < t.Minutes) merged[t.Key] = t.Minutes;
        var most = merged.Where(m => m.Value > 0)
            .Select(m => (m.Key, names.TryGetValue(m.Key, out var n) ? n : fallback.GetValueOrDefault(m.Key) ?? m.Key, m.Value))
            .OrderByDescending(m => m.Value)
            .Take(top)
            .ToList();

        return new PlayStatsData(days, weeks, most, weeks[^1].Item2, weeks.Count > 1 ? weeks[^2].Item2 : 0,
                                 merged.Values.Sum(), sessions.Count, sessions.Count == 0 ? 0 : sessions.Max(s => s.Minutes));
    }

    /// <summary>"2 h 05 min" / "45 min" (the caller may translate the units).</summary>
    public static string Format(int minutes)
    {
        var (h, m) = PlayHistory.Split(minutes);
        return h > 0 ? $"{h} h {m:00} min" : $"{m} min";
    }
}
