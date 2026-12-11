using System.Windows;
using System.Windows.Media;
using XenonLauncher.Core;

namespace XenonLauncher.App;

// The statistics panel of the full-screen mode: a page that fills the screen and scrolls with the controller. It uses the same view as the desktop mode
// (StatsView) with larger type and the glass cards of this mode.
public partial class MainWindow
{
    private void BuildStats()
    {
        StatsScroll.ScrollToTop();
        var cards = _all.Concat(_notInstalled);
        var data = PlayLog.Stats(_all);
        var glass = new SolidColorBrush(Color.FromArgb(0xB0, 0x1A, 0x21, 0x30));
        var extras = StatsExtras.From(cards, key =>
        {
            var card = _all.FirstOrDefault(c => c.Key == key);
            if (card is null) return null;
            card.EnsureCoverLoaded();
            return card.Cover ?? card.Wide;
        });
        StatsHost.Content = StatsView.Build(data, glass, (Brush)FindResource("TextSoft"), (Brush)FindResource("AccentGrad"), 1.9, extras, Brushes.White);
    }
}
