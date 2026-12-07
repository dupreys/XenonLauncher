using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using XenonLauncher.Core;

namespace XenonLauncher.App;

// The statistics panel of the full-screen mode: a wide page that shows everything at once (no scrolling): the totals, the days of the last
// week with their hours, the weeks, and the most played games with cover and time.
public partial class MainWindow
{
    private void BuildStats()
    {
        StatsScroll.ScrollToTop();
        StatsHost.Content = BuildStatsFull(PlayLog.Stats(_all));
    }

    private UIElement BuildStatsFull(PlayStatsData data)
    {
        var soft = (Brush)FindResource("TextSoft");
        var muted = (Brush)FindResource("TextMuted");
        var accent = (Brush)FindResource("AccentGrad");
        var glass = new SolidColorBrush(Color.FromArgb(0x99, 0x12, 0x17, 0x22));
        var line = new SolidColorBrush(Color.FromArgb(0x1F, 255, 255, 255));
        var idleBar = new SolidColorBrush(Color.FromArgb(0x88, 0x5B, 0x8F, 0xC4));
        var culture = CultureInfo.CurrentUICulture;

        TextBlock Text(string text, double size, Brush? brush = null, FontWeight? weight = null, TextAlignment align = TextAlignment.Left) => new()
        {
            Text = text, FontSize = size, Foreground = brush ?? Brushes.White, FontWeight = weight ?? FontWeights.Normal, TextAlignment = align,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Border Card(UIElement child) => new()
        {
            Background = glass, BorderBrush = line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(24),
            Padding = new Thickness(26, 20, 26, 22), Child = child,
        };

        if (data.IsEmpty)
        {
            var empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 70, 0, 70) };
            empty.Children.Add(new EmptyArt { Data = (Geometry)FindResource("IcoChart") });
            empty.Children.Add(new TextBlock
            {
                Text = AppTexts.T("Ainda não há partidas registradas. Jogue pelo launcher e o tempo aparece aqui."), FontSize = 24, Foreground = soft,
                TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 720, Margin = new Thickness(0, 24, 0, 0),
            });
            return empty;
        }

        var root = new StackPanel();

        // The four totals
        var tiles = new UniformGrid { Columns = 4, Margin = new Thickness(-8, 0, -8, 0) };
        void Tile(string label, string value, bool hot = false)
        {
            var stack = new StackPanel();
            stack.Children.Add(Text(value, 38, hot ? (Brush)FindResource("Ring") : Brushes.White, FontWeights.Bold));
            stack.Children.Add(Text(AppTexts.T(label), 18, muted));
            var card = Card(stack);
            card.Margin = new Thickness(8, 0, 8, 0);
            tiles.Children.Add(card);
        }
        Tile("Esta semana", PlayStats.Format(data.ThisWeek), true);
        Tile("Semana passada", PlayStats.Format(data.LastWeek));
        Tile("Total", PlayStats.Format(data.TotalMinutes));
        Tile("Maior sessão", PlayStats.Format(data.LongestSessionMinutes));
        root.Children.Add(tiles);

        // Bars with the time above each one and the label below
        FrameworkElement Bars(IReadOnlyList<(string Label, string Sub, int Minutes)> items, double barMax, double valueSize, double labelSize, bool highlightLast)
        {
            var max = Math.Max(1, items.Max(i => i.Minutes));
            var grid = new Grid();
            for (var i = 0; i < items.Count; i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                var column = new Grid { Margin = new Thickness(6, 0, 6, 0) };
                column.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                column.RowDefinitions.Add(new RowDefinition { Height = new GridLength(barMax) });
                column.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var minutes = items[i].Minutes;
                var value = Text(minutes == 0 ? "–" : PlayStats.Format(minutes), valueSize, minutes == 0 ? muted : Brushes.White, FontWeights.SemiBold, TextAlignment.Center);
                value.Margin = new Thickness(0, 0, 0, 6);
                column.Children.Add(value);
                var holder = new Grid();
                Grid.SetRow(holder, 1);
                var last = highlightLast && i == items.Count - 1;
                holder.Children.Add(new Border
                {
                    Height = minutes == 0 ? 4 : Math.Max(12, barMax * minutes / max), VerticalAlignment = VerticalAlignment.Bottom,
                    HorizontalAlignment = HorizontalAlignment.Stretch, MaxWidth = 84, CornerRadius = new CornerRadius(10),
                    Background = minutes == 0 ? line : last ? accent : idleBar,
                });
                column.Children.Add(holder);
                var labels = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
                labels.Children.Add(Text(items[i].Label, labelSize, last ? Brushes.White : soft, last ? FontWeights.SemiBold : FontWeights.Normal, TextAlignment.Center));
                if (items[i].Sub.Length > 0) labels.Children.Add(Text(items[i].Sub, labelSize - 4, muted, null, TextAlignment.Center));
                Grid.SetRow(labels, 2);
                column.Children.Add(labels);
                Grid.SetColumn(column, i);
                grid.Children.Add(column);
            }
            return grid;
        }

        // Left: the last 7 days and the weeks
        var left = new StackPanel();
        var daysBox = new StackPanel();
        daysBox.Children.Add(Text(AppTexts.T("Últimos 7 dias"), 24, null, FontWeights.SemiBold));
        daysBox.Children.Add(new Border { Height = 14 });
        daysBox.Children.Add(Bars(data.Days.Select(d =>
        {
            var name = culture.DateTimeFormat.GetAbbreviatedDayName(d.Day.DayOfWeek).TrimEnd('.');
            return (char.ToUpper(name[0], culture) + name[1..], d.Day.ToString("dd/MM", culture), d.Minutes);
        }).ToList(), 170, 17, 19, true));
        left.Children.Add(Card(daysBox));

        var weeksBox = new StackPanel();
        weeksBox.Children.Add(Text(AppTexts.T("Por semana"), 24, null, FontWeights.SemiBold));
        weeksBox.Children.Add(new Border { Height = 12 });
        weeksBox.Children.Add(Bars(data.Weeks.Select(w => (w.WeekStart.ToString("dd/MM", culture), "", w.Minutes)).ToList(), 90, 14, 16, true));
        var weeks = Card(weeksBox);
        weeks.Margin = new Thickness(0, 18, 0, 0);
        left.Children.Add(weeks);

        // Right: most played
        var topBox = new StackPanel();
        topBox.Children.Add(Text(AppTexts.T("Mais jogados"), 24, null, FontWeights.SemiBold));
        topBox.Children.Add(new Border { Height = 10 });
        if (data.MostPlayed.Count == 0) topBox.Children.Add(Text(AppTexts.T("Nenhum jogo com tempo registrado ainda."), 20, muted));
        var topMinutes = Math.Max(1, data.MostPlayed.Count == 0 ? 1 : data.MostPlayed[0].Minutes);
        var rank = 1;
        foreach (var game in data.MostPlayed.Take(7))
        {
            var row = new Grid { Margin = new Thickness(0, 7, 0, 7) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = rank++.ToString(CultureInfo.CurrentCulture), FontSize = 22, FontWeight = FontWeights.Bold, Foreground = muted, VerticalAlignment = VerticalAlignment.Center });

            var cover = new Border { Width = 58, Height = 58, CornerRadius = new CornerRadius(14), Background = (Brush)FindResource("Surface"), Margin = new Thickness(0, 0, 16, 0), ClipToBounds = true };
            var card = _all.FirstOrDefault(c => c.Key == game.Key);
            if (card is not null)
            {
                card.EnsureCoverLoaded();
                if ((card.Cover ?? card.Wide) is { } art)
                {
                    cover.Clip = new RectangleGeometry(new Rect(0, 0, 58, 58), 14, 14);
                    cover.Child = new Image { Source = art, Stretch = Stretch.UniformToFill };
                }
            }
            Grid.SetColumn(cover, 1);
            row.Children.Add(cover);

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(Text(game.Name, 22, null, FontWeights.SemiBold));
            var track = new Grid { Height = 8, Margin = new Thickness(0, 8, 0, 0) };
            track.Children.Add(new Border { Background = line, CornerRadius = new CornerRadius(4) });
            var share = Math.Max(0.03, (double)game.Minutes / topMinutes);
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(share, GridUnitType.Star) });
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - share, GridUnitType.Star) });
            track.Children.Add(new Border { Background = accent, CornerRadius = new CornerRadius(4) });
            info.Children.Add(track);
            Grid.SetColumn(info, 2);
            row.Children.Add(info);

            var time = Text(PlayStats.Format(game.Minutes), 22, Brushes.White, FontWeights.SemiBold, TextAlignment.Right);
            time.Margin = new Thickness(18, 0, 0, 0);
            time.MinWidth = 120;
            time.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(time, 3);
            row.Children.Add(time);
            topBox.Children.Add(row);
        }
        var right = Card(topBox);

        var body = new Grid { Margin = new Thickness(0, 18, 0, 0) };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.Children.Add(left);
        Grid.SetColumn(right, 2);
        body.Children.Add(right);
        root.Children.Add(body);
        return root;
    }
}
