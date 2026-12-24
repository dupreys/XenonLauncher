using System.Windows;
using System.Windows.Media;

namespace XenonLauncher.App;

// The captures of the Game Bar (photos and videos), in the full-screen mode: a panel like the statistics one, with the grid and the viewer of MediaView.
public partial class MainWindow
{
    private MediaView? _media;

    private void BuildMedia()
    {
        MediaScroll.ScrollToTop();
        _media = new MediaView(new SolidColorBrush(Color.FromArgb(0xB0, 0x1A, 0x21, 0x30)), (Brush)FindResource("TextSoft"), (Brush)FindResource("AccentGrad"), 1.6, Brushes.White)
        {
            Say = text => Say(text),
            StateChanged = ShowHints,
        };
        MediaHost.Content = _media;
        ShowHints();
    }

    private void DisposeMedia()
    {
        MediaHost.Content = null; // Unloaded stops a video that is still playing
        _media = null;
        ShowHints();
    }

}
