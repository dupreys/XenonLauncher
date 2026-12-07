using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using XenonLauncher.Core;

namespace XenonLauncher.App;

/// <summary>The statistics screen (summary, last 7 days, weeks, most played), drawn the same way in both modes; only sizes and brushes differ.</summary>
public static class StatsView
{
    private static TextBlock With(this TextBlock block, Brush? brush) { if (brush is not null) block.Foreground = brush; return block; }

    public static StackPanel Build(PlayStatsData data, Brush card, Brush soft, Brush accent, double scale)
    {
        double F(double size) => Math.Round(size * scale);
        var root = new StackPanel();

        TextBlock Text(string text, double size, Brush? brush = null, FontWeight? weight = null, TextAlignment align = TextAlignment.Left) =>
            new TextBlock { Text = text, FontSize = F(size), FontWeight = weight ?? FontWeights.Normal, TextAlignment = align, TextTrimming = TextTrimming.CharacterEllipsis }.With(brush);

        Border Section(string title) => new() { Margin = new Thickness(0, F(20), 0, F(8)), Child = Text(AppTexts.T(title), 15, soft, FontWeights.SemiBold) };

        if (data.IsEmpty)
        {
            root.Children.Add(new TextBlock { Text = AppTexts.T("Ainda não há partidas registradas. Jogue pelo launcher e o tempo aparece aqui."), FontSize = F(14), Foreground = soft, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, F(8), 0, 0) });
            return root;
        }

        // Summary
        var summary = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 0) };
        void Tile(string label, string value)
        {
            var stack = new StackPanel();
            stack.Children.Add(Text(value, 22, null, FontWeights.SemiBold));
            stack.Children.Add(Text(AppTexts.T(label), 12, soft));
            summary.Children.Add(new Border { Background = card, CornerRadius = new CornerRadius(F(8)), Padding = new Thickness(F(14), F(10), F(14), F(10)), Margin = new Thickness(0, 0, F(8), 0), Child = stack });
        }
        Tile("Esta semana", PlayStats.Format(data.ThisWeek));
        Tile("Semana passada", PlayStats.Format(data.LastWeek));
        Tile("Total", PlayStats.Format(data.TotalMinutes));
        Tile("Maior sessão", PlayStats.Format(data.LongestSessionMinutes));
        root.Children.Add(summary);

        // Bars
        FrameworkElement Bars(IReadOnlyList<(string Label, int Minutes)> items)
        {
            var max = Math.Max(1, items.Max(i => i.Minutes));
            var grid = new Grid { Height = F(150) };
            for (var i = 0; i < items.Count; i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                var column = new Grid { Margin = new Thickness(F(4), 0, F(4), 0) };
                column.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                column.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                column.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var value = Text(items[i].Minutes == 0 ? "" : PlayStats.Format(items[i].Minutes), 11, soft, null, TextAlignment.Center);
                column.Children.Add(value);
                var barHolder = new Grid();
                Grid.SetRow(barHolder, 1);
                var height = items[i].Minutes == 0 ? F(3) : Math.Max(F(6), F(100) * items[i].Minutes / max);
                barHolder.Children.Add(new Border { Height = height, VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(F(4)), Background = items[i].Minutes == 0 ? card : accent });
                column.Children.Add(barHolder);
                var label = Text(items[i].Label, 11, soft, null, TextAlignment.Center);
                Grid.SetRow(label, 2);
                column.Children.Add(label);
                Grid.SetColumn(column, i);
                grid.Children.Add(column);
            }
            return grid;
        }

        var culture = CultureInfo.CurrentUICulture;
        root.Children.Add(Section("Últimos 7 dias"));
        root.Children.Add(Bars(data.Days.Select(d => (culture.DateTimeFormat.GetAbbreviatedDayName(d.Day.DayOfWeek), d.Minutes)).ToList()));
        root.Children.Add(Section("Por semana"));
        root.Children.Add(Bars(data.Weeks.Select(w => (w.WeekStart.ToString("dd/MM", culture), w.Minutes)).ToList()));

        // Most played
        root.Children.Add(Section("Mais jogados"));
        if (data.MostPlayed.Count == 0) root.Children.Add(Text(AppTexts.T("Nenhum jogo com tempo registrado ainda."), 14, soft));
        var top = Math.Max(1, data.MostPlayed.Count == 0 ? 1 : data.MostPlayed[0].Minutes);
        var rank = 1;
        foreach (var game in data.MostPlayed)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, F(6)) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(F(28)) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = F(300) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(Text(rank++.ToString(CultureInfo.CurrentCulture), 14, soft));
            var name = Text(game.Name, 14);
            Grid.SetColumn(name, 1);
            row.Children.Add(name);
            var track = new Grid { Height = F(8), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(F(12), 0, F(12), 0) };
            track.Children.Add(new Border { Background = card, CornerRadius = new CornerRadius(F(4)) });
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.02, (double)game.Minutes / top), GridUnitType.Star) });
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, 1 - (double)game.Minutes / top), GridUnitType.Star) });
            var fill = new Border { Background = accent, CornerRadius = new CornerRadius(F(4)) };
            track.Children.Add(fill);
            Grid.SetColumn(track, 2);
            row.Children.Add(track);
            var time = Text(PlayStats.Format(game.Minutes), 13, soft);
            Grid.SetColumn(time, 3);
            row.Children.Add(time);
            root.Children.Add(row);
        }
        return root;
    }
}
