using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using XenonLauncher.Core;

namespace XenonLauncher.App;

/// <summary>What the statistics screen shows besides the play history: the library by store and the covers.</summary>
public sealed class StatsExtras
{
    public IReadOnlyList<(string Label, int Owned, int Installed)> Library { get; init; } = Array.Empty<(string, int, int)>();
    public int Favorites { get; init; }
    public Func<string, ImageSource?>? Cover { get; init; }

    public static StatsExtras From(IEnumerable<GameCard> cards, Func<string, ImageSource?>? cover)
    {
        var list = cards.GroupBy(c => c.Key).Select(g => g.First()).ToList();
        return new StatsExtras
        {
            Library = list.GroupBy(c => c.SourceLabel).Select(g => (g.Key, g.Count(), g.Count(c => !c.IsNotInstalled))).OrderByDescending(t => t.Item2).ToList(),
            Favorites = list.Count(c => c.IsFavorite),
            Cover = cover,
        };
    }
}

/// <summary>The statistics screen (totals, days, weeks, weekdays, hours, months, most played, recent sessions, library), the same in both modes; only sizes and brushes differ.</summary>
public static class StatsView
{
    private static TextBlock With(this TextBlock block, Brush? brush) { if (brush is not null) block.Foreground = brush; return block; }

    public static StackPanel Build(PlayStatsData data, Brush card, Brush soft, Brush accent, double scale, StatsExtras? extras = null, Brush? text = null)
    {
        double F(double size) => Math.Round(size * scale);
        var root = new StackPanel();
        var culture = CultureInfo.CurrentUICulture;
        var gap = F(12);
        var edge = new SolidColorBrush(Color.FromArgb(0x1A, 255, 255, 255));

        TextBlock Text(string value, double size, Brush? brush = null, FontWeight? weight = null, TextAlignment align = TextAlignment.Left) =>
            new TextBlock { Text = value, FontSize = F(size), FontWeight = weight ?? FontWeights.Normal, TextAlignment = align, TextTrimming = TextTrimming.CharacterEllipsis }.With(brush ?? text);
        Border Card(UIElement child, Thickness? margin = null) => new()
        {
            Background = card, BorderBrush = edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(F(14)), Padding = new Thickness(F(18), F(14), F(18), F(16)), Margin = margin ?? new Thickness(0), Child = child,
        };
        StackPanel Titled(string title, string? note = null)
        {
            var box = new StackPanel();
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, F(10)) };
            head.Children.Add(Text(AppTexts.T(title), 15, null, FontWeights.SemiBold));
            if (!string.IsNullOrEmpty(note)) { var n = Text("   " + note, 12, soft); n.VerticalAlignment = VerticalAlignment.Bottom; head.Children.Add(n); }
            box.Children.Add(head);
            return box;
        }
        Grid Two(UIElement a, UIElement b, double leftWeight = 1)
        {
            var grid = new Grid { Margin = new Thickness(0, gap, 0, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(leftWeight, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.Children.Add(a);
            Grid.SetColumn(b, 2);
            grid.Children.Add(b);
            return grid;
        }

        if (data.IsEmpty)
        {
            root.Children.Add(new TextBlock { Text = AppTexts.T("Ainda não há partidas registradas. Jogue pelo launcher e o tempo aparece aqui."), FontSize = F(14), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, F(8), 0, 0) }.With(soft));
            return root;
        }

        // ---- Totals: this week (highlighted) and four small ones
        string Delta()
        {
            if (data.LastWeek <= 0) return "";
            var pct = (int)Math.Round((data.ThisWeek - data.LastWeek) * 100.0 / data.LastWeek);
            return (pct >= 0 ? "▲ +" : "▼ ") + pct + "% " + AppTexts.T("vs. semana passada");
        }
        var hero = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        hero.Children.Add(Text(AppTexts.T("Esta semana"), 13, soft));
        var big = Text(PlayStats.Format(data.ThisWeek), 38, null, FontWeights.Bold);
        big.Foreground = accent;
        hero.Children.Add(big);
        if (Delta() is { Length: > 0 } delta) hero.Children.Add(Text(delta, 13, soft));
        var heroBack = new Border { CornerRadius = new CornerRadius(F(14)), Background = accent, Opacity = 0.14 };
        var heroGrid = new Grid();
        heroGrid.Children.Add(heroBack);
        hero.Margin = new Thickness(F(22), F(16), F(22), F(16));
        heroGrid.Children.Add(hero);
        var heroCard = new Border { Background = card, BorderBrush = edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(F(14)), Margin = new Thickness(0, 0, gap, 0), Child = heroGrid };

        var tiles = new UniformGrid { Columns = 4 };
        void Tile(string label, string value)
        {
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(Text(value, 20, null, FontWeights.SemiBold));
            stack.Children.Add(Text(AppTexts.T(label), 12, soft));
            tiles.Children.Add(Card(stack, new Thickness(0, 0, gap, 0)));
        }
        string Days(int n) => n + " " + AppTexts.T(n == 1 ? "dia" : "dias");
        Tile("Últimos 30 dias", PlayStats.Format(data.Last30Days));
        Tile("Total", PlayStats.Format(data.TotalMinutes));
        Tile("Média por sessão", PlayStats.Format(data.AverageSessionMinutes));
        Tile("Sequência atual", Days(data.Streak));
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = F(230) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.6, GridUnitType.Star) });
        top.Children.Add(heroCard);
        Grid.SetColumn(tiles, 1);
        tiles.Margin = new Thickness(0, 0, -gap, 0);
        top.Children.Add(tiles);
        root.Children.Add(top);

        // ---- Bars
        FrameworkElement Bars(IReadOnlyList<(string Label, int Minutes)> items, double height, bool highlightLast, bool values = true, Func<int, bool>? showLabel = null)
        {
            var max = Math.Max(1, items.Max(i => i.Minutes));
            var grid = new Grid { Height = F(height) + F(values ? 38 : 22) };
            for (var i = 0; i < items.Count; i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                var column = new Grid { Margin = new Thickness(F(items.Count > 12 ? 1.5 : 4), 0, F(items.Count > 12 ? 1.5 : 4), 0) };
                column.RowDefinitions.Add(new RowDefinition { Height = values ? GridLength.Auto : new GridLength(0) });
                column.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                column.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var minutes = items[i].Minutes;
                if (values && minutes > 0) column.Children.Add(Text(PlayStats.Format(minutes), 10.5, soft, null, TextAlignment.Center));
                var holder = new Grid();
                Grid.SetRow(holder, 1);
                var last = highlightLast && i == items.Count - 1;
                holder.Children.Add(new Border
                {
                    Height = minutes == 0 ? F(3) : Math.Max(F(6), F(height) * minutes / max), VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(F(5)),
                    Background = minutes == 0 ? new SolidColorBrush(Color.FromArgb(0x30, 128, 128, 128)) : accent, Opacity = last || !highlightLast ? 1 : 0.62,
                });
                column.Children.Add(holder);
                var label = Text(showLabel is null || showLabel(i) ? items[i].Label : "", 11, last ? null : soft, last ? FontWeights.SemiBold : null, TextAlignment.Center);
                label.TextTrimming = TextTrimming.None;
                label.TextWrapping = TextWrapping.NoWrap;
                Grid.SetRow(label, 2);
                column.Children.Add(label);
                Grid.SetColumn(column, i);
                grid.Children.Add(column);
            }
            return grid;
        }
        string Day(DayOfWeek d) { var n = culture.DateTimeFormat.GetAbbreviatedDayName(d).TrimEnd('.'); return char.ToUpper(n[0], culture) + n[1..]; }

        var days = Titled("Últimos 7 dias");
        days.Children.Add(Bars(data.Days.Select(d => (Day(d.Day.DayOfWeek), d.Minutes)).ToList(), 100, true));

        // ---- Most played (top 5, with covers)
        var most = Titled("Mais jogados");
        if (data.MostPlayed.Count == 0) most.Children.Add(Text(AppTexts.T("Nenhum jogo com tempo registrado ainda."), 14, soft));
        var topMinutes = Math.Max(1, data.MostPlayed.Count == 0 ? 1 : data.MostPlayed[0].Minutes);
        var rank = 1;
        var track0 = new SolidColorBrush(Color.FromArgb(0x30, 128, 128, 128));
        foreach (var game in data.MostPlayed.Take(5))
        {
            var row = new Grid { Margin = new Thickness(0, F(4), 0, F(4)) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(F(24)) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(Text((rank++).ToString(culture), 14, soft).Center());
            var art = extras?.Cover?.Invoke(game.Key);
            var cover = new Border { Width = F(36), Height = F(36), CornerRadius = new CornerRadius(F(8)), Margin = new Thickness(0, 0, F(12), 0), Background = track0 };
            if (art is not null)
            {
                cover.Child = new Image { Source = art, Stretch = Stretch.UniformToFill };
                cover.Clip = new RectangleGeometry(new Rect(0, 0, F(36), F(36)), F(8), F(8));
            }
            Grid.SetColumn(cover, 1);
            row.Children.Add(cover);
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(Text(game.Name, 14, null, FontWeights.SemiBold));
            var track = new Grid { Height = F(5), Margin = new Thickness(0, F(5), 0, 0) };
            track.Children.Add(new Border { Background = track0, CornerRadius = new CornerRadius(F(3)) });
            var share = Math.Max(0.03, (double)game.Minutes / topMinutes);
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(share, GridUnitType.Star) });
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, 1 - share), GridUnitType.Star) });
            track.Children.Add(new Border { Background = accent, CornerRadius = new CornerRadius(F(3)) });
            info.Children.Add(track);
            Grid.SetColumn(info, 2);
            row.Children.Add(info);
            var time = Text(PlayStats.Format(game.Minutes), 13, soft, null, TextAlignment.Right);
            time.Margin = new Thickness(F(14), 0, 0, 0);
            time.MinWidth = F(84);
            time.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(time, 3);
            row.Children.Add(time);
            most.Children.Add(row);
        }
        root.Children.Add(Two(Card(days), Card(most), 1.15));

        // ---- Weeks and the hours of the day
        var weeks = Titled("Por semana", AppTexts.T("últimas 8"));
        weeks.Children.Add(Bars(data.Weeks.Select(w => (w.WeekStart.ToString("dd/MM", culture), w.Minutes)).ToList(), 90, true));
        var hourNote = data.ByHour.Max() > 0 ? AppTexts.T("mais ativo") + ": " + Array.IndexOf(data.ByHour.ToArray(), data.ByHour.Max()) + "h" : null;
        var hours = Titled("Horário em que você joga", hourNote);
        hours.Children.Add(Bars(Enumerable.Range(0, 24).Select(i => (i + "h", data.ByHour[i])).ToList(), 90, false, false, i => i % 3 == 0));
        root.Children.Add(Two(Card(weeks), Card(hours), 1.15));
        return root;
    }

    private static TextBlock Center(this TextBlock block) { block.VerticalAlignment = VerticalAlignment.Center; return block; }
}
