using System.IO;
using System.Windows;
using XenonLauncher.Core.Settings;

namespace XenonLauncher.App;

public partial class App : Application
{
    public static SettingsStore Store { get; } = new();

    public static AppSettings Settings { get; private set; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        Settings = Store.Load();
        XenonLauncher.Core.Loc.Set("pt-BR");

        // An unexpected error in one handler should not close the launcher: write it down and carry on.
        DispatcherUnhandledException += (_, args) =>
        {
            CrashLog.Write(args.Exception);
            args.Handled = true;
        };

        // Hovering a control focuses it, so the mouse and the controller share one highlight.
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.Button), System.Windows.Input.Mouse.MouseEnterEvent, new System.Windows.Input.MouseEventHandler(OnHoverFocus));
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.Primitives.ToggleButton), System.Windows.Input.Mouse.MouseEnterEvent, new System.Windows.Input.MouseEventHandler(OnHoverFocus));
        base.OnStartup(e);
    }

    private static void OnHoverFocus(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is UIElement { IsEnabled: true, Focusable: true, IsVisible: true } element && Current.MainWindow is { IsActive: true })
            element.Focus();
    }
}

internal static class CrashLog
{
    public static string FilePath => Path.Combine(SettingsStore.DefaultDirectory, "crash.log");

    public static void Write(Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.DefaultDirectory);
            if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 512 * 1024) File.Delete(FilePath);
            File.AppendAllText(FilePath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch (Exception io) when (io is IOException or UnauthorizedAccessException)
        {
            // Nothing more can be done if even the log cannot be written.
        }
    }
}
