using System.Windows;
using System.Windows.Media;

namespace XenonLauncher.App;

public partial class DesktopWindow
{
    /// <summary>"Mídias" page: the captures of the Game Bar, with a viewer (view only) and delete to the Recycle Bin.</summary>
    private void ShowMediaPage()
    {
        PageContent.Children.Clear();
        PageContent.Children.Add(new MediaView((Brush)FindResource("DCard"), (Brush)FindResource("DTextSoft"), (Brush)FindResource("DAccent"), 1.0, (Brush)FindResource("DText"))
        {
            Say = text => Say(text),
        });
    }
}
