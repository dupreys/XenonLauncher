using System.IO;
using System.Windows;
using XenonLauncher.Core.Settings;

namespace XenonLauncher.App;

public partial class App : Application
{
    public static SettingsStore Store { get; } = new();

    public static AppSettings Settings { get; private set; } = new();

    /// <summary>True when the launcher is really closing (quit from the tray, Windows shutting down): the desktop window then no longer hides in the tray.</summary>
    public static bool Exiting { get; set; }

    private static Mutex? _instance;
    private static EventWaitHandle? _showSignal;

    protected override void OnStartup(StartupEventArgs e)
    {
        // One launcher at a time: opening it again brings the running one to the front (it may be hidden in the tray).
        // The Xbox full-screen experience always gets its own start.
        if (!XboxMode.Active)
        {
            _instance = new Mutex(true, "XenonLauncher.SingleInstance", out var first);
            if (!first)
            {
                try { EventWaitHandle.OpenExisting("XenonLauncher.Show").Set(); } catch (Exception) { }
                Shutdown();
                return;
            }
            _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "XenonLauncher.Show");
            var waiter = new Thread(() =>
            {
                while (_showSignal.WaitOne()) Dispatcher.BeginInvoke(new Action(ShowRunningWindow));
            }) { IsBackground = true };
            waiter.Start();
        }
        SessionEnding += (_, _) => Exiting = true;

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

        // The window of the chosen mode (Settings > Sistema > Iniciar no modo); the Xbox full-screen experience always uses the full-screen mode.
        var window = ModeSwitch.Create(Settings.StartMode);
        MainWindow = window;
        // Started by Windows in desktop mode: stay in the tray instead of opening the window.
        var byWindows = Environment.GetCommandLineArgs().Skip(1).Any(a => a.Equals("--startup", StringComparison.OrdinalIgnoreCase));
        if (byWindows && window is DesktopWindow desktop && Settings.TrayOnClose && Settings.StartInTray) desktop.StartInTray();
        else window.Show();
    }

    private static void ShowRunningWindow()
    {
        if (Current.MainWindow is DesktopWindow desktop) desktop.ShowFromTray();
        else if (Current.MainWindow is { } window) { window.Show(); window.Activate(); }
    }

    private static void OnHoverFocus(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is UIElement { IsEnabled: true, Focusable: true, IsVisible: true } element && Current.MainWindow is MainWindow { IsActive: true })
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
