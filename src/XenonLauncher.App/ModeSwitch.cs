using System.Windows;

namespace XenonLauncher.App;

/// <summary>Switches between the full-screen mode and the desktop mode without closing the launcher.</summary>
internal static class ModeSwitch
{
    public static bool Available => !XboxMode.Active; // in the Xbox full-screen experience the launcher stays full screen

    public static void To(string mode, Window from)
    {
        if (!Available) return;
        if (from is DesktopWindow desktop) desktop.ForceClose = true; // really close it, do not hide it in the tray
        Window next = mode == "Desktop" ? new DesktopWindow() : new MainWindow();
        Application.Current.MainWindow = next;
        next.Show();
        next.Activate();
        from.Close();
    }

    public static Window Create(string mode) => mode == "Desktop" && Available ? new DesktopWindow() : new MainWindow();
}
