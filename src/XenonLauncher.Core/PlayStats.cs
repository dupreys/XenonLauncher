namespace XenonLauncher.Core;

/// <summary>Numbers for the statistics screens, worked out from the launcher's own records (pure, so it is testable).</summary>
public sealed record PlayStatsData(
    IReadOnlyList<(DateTime Day, int Minutes)> Days,
    IReadOnlyList<(DateTime WeekStart, int Minutes)> Weeks,
    IReadOnlyList<(string Key, string Name, int Minutes)> MostPlayed,
    int ThisWeek, int LastWeek, int TotalMinutes, int Sessions, int LongestSessionMinutes)
{
    public bool IsEmpty => TotalMinutes == 0 && Sessions == 0;

    /// <summary>Minutes in the last 30 days.</summary>
    public int Last30Days { get; init; }
    /// <summary>Days with at least one session (inside the recorded history).</summary>
    public int ActiveDays { get; init; }
    /// <summary>Consecutive days played up to today (yesterday still counts when today has not started).</summary>
    public int Streak { get; init; }
    public int BestStreak { get; init; }
    public int AverageSessionMinutes { get; init; }
    public int AveragePerActiveDay { get; init; }
    public int GamesPlayed { get; init; }
    /// <summary>Minutes per weekday, Monday first.</summary>
    public IReadOnlyList<int> ByWeekday { get; init; } = new int[7];
    /// <summary>Minutes per hour of the day the session started (0-23).</summary>
    public IReadOnlyList<int> ByHour { get; init; } = new int[24];
    /// <summary>The last six months, oldest first.</summary>
    public IReadOnlyList<(DateTime Month, int Minutes)> Months { get; init; } = Array.Empty<(DateTime, int)>();
    /// <summary>The busiest day recorded.</summary>
    public (DateTime Day, int Minutes)? BusiestDay { get; init; }
    /// <summary>Newest first.</summary>
    public IReadOnlyList<(string Key, string Name, DateTime Start, int Minutes)> Recent { get; init; } = Array.Empty<(string, string, DateTime, int)>();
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

        var local = sessions.Select(s => (s.Key, Name: s.Name, Start: s.Start.ToLocalTime().DateTime, s.Minutes)).ToList();
        var perDayAll = local.GroupBy(s => s.Start.Date).ToDictionary(g => g.Key, g => g.Sum(s => s.Minutes));
        var byWeekday = new int[7];
        var byHour = new int[24];
        foreach (var s in local) { byWeekday[((int)s.Start.DayOfWeek + 6) % 7] += s.Minutes; byHour[s.Start.Hour] += s.Minutes; }

        // streaks: runs of consecutive days with play
        var best = 0; var run = 0; DateTime? previous = null;
        foreach (var day in perDayAll.Keys.OrderBy(d => d))
        {
            run = previous is { } p && (day - p).Days == 1 ? run + 1 : 1;
            best = Math.Max(best, run);
            previous = day;
        }
        var streak = 0;
        var cursor = today.Date;
        if (!perDayAll.ContainsKey(cursor)) cursor = cursor.AddDays(-1);
        while (perDayAll.ContainsKey(cursor)) { streak++; cursor = cursor.AddDays(-1); }

        var monthStart = new DateTime(today.Year, today.Month, 1);
        var months = Enumerable.Range(0, 6).Select(i => monthStart.AddMonths(-(5 - i)))
            .Select(m => (m, local.Where(s => s.Start.Year == m.Year && s.Start.Month == m.Month).Sum(s => s.Minutes))).ToList();
        var busiest = perDayAll.Count == 0 ? ((DateTime, int)?)null : perDayAll.OrderByDescending(p => p.Value).Select(p => (p.Key, p.Value)).First();
        var since30 = today.Date.AddDays(-29);

        return new PlayStatsData(days, weeks, most, weeks[^1].Item2, weeks.Count > 1 ? weeks[^2].Item2 : 0,
                                 merged.Values.Sum(), sessions.Count, sessions.Count == 0 ? 0 : sessions.Max(s => s.Minutes))
        {
            Last30Days = local.Where(s => s.Start.Date >= since30).Sum(s => s.Minutes),
            ActiveDays = perDayAll.Count,
            Streak = streak,
            BestStreak = best,
            AverageSessionMinutes = sessions.Count == 0 ? 0 : (int)Math.Round(sessions.Average(s => s.Minutes)),
            AveragePerActiveDay = perDayAll.Count == 0 ? 0 : (int)Math.Round(perDayAll.Values.Average()),
            GamesPlayed = merged.Count(m => m.Value > 0),
            ByWeekday = byWeekday,
            ByHour = byHour,
            Months = months,
            BusiestDay = busiest,
            Recent = local.OrderByDescending(s => s.Start).Take(8)
                          .Select(s => (s.Key, names.TryGetValue(s.Key, out var n) ? n : s.Name, s.Start, s.Minutes)).ToList(),
        };
    }

    /// <summary>"2 h 05 min" / "45 min" (the caller may translate the units).</summary>
    public static string Format(int minutes)
    {
        var (h, m) = PlayHistory.Split(minutes);
        return h > 0 ? $"{h} h {m:00} min" : $"{m} min";
    }
}
