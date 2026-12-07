using System.Windows;

namespace XenonLauncher.App;

public partial class DesktopWindow
{
    /// <summary>"Estatísticas" page: time played this week, per day and week, and the most played games.</summary>
    private void ShowStatsPage()
    {
        var data = PlayLog.Stats(AllCards);
        PageContent.Children.Clear();
        PageContent.Children.Add(StatsView.Build(data, (System.Windows.Media.Brush)FindResource("DCard"), (System.Windows.Media.Brush)FindResource("DTextSoft"), (System.Windows.Media.Brush)FindResource("DAccent"), 1.0));
    }
}
