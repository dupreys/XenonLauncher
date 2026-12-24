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

    /// <summary>Every download, shared by the full-screen and the desktop mode (it goes on when the mode is switched).</summary>
    internal static DownloadCenter Downloads { get; private set; } = null!;

    private static Mutex? _instance;
    private static EventWaitHandle? _showSignal;

    protected override void OnStartup(StartupEventArgs e)
    {
        // One launcher at a time: opening it again brings the running one to the front (it may be hidden in the tray).
        // The Xbox full-screen experience always gets its own start.
        if (XboxMode.Active)
        {
            // Windows entered the Xbox full-screen experience: a launcher already running (maybe in desktop mode) goes to full screen too.
            try { EventWaitHandle.OpenExisting("XenonLauncher.Fullscreen").Set(); } catch (Exception) { }
        }
        else
        {
            _instance = new Mutex(true, "XenonLauncher.SingleInstance", out var first);
            if (!first)
            {
                try { EventWaitHandle.OpenExisting("XenonLauncher.Show").Set(); } catch (Exception) { }
                Shutdown();
                return;
            }
            _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "XenonLauncher.Show");
            var fullscreenSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "XenonLauncher.Fullscreen");
            new Thread(() =>
            {
                while (fullscreenSignal.WaitOne()) Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (Current.MainWindow is DesktopWindow desktop) ModeSwitch.To("Fullscreen", desktop);
                    else if (Current.MainWindow is { } window) { window.Show(); window.Activate(); }
                }));
            }) { IsBackground = true }.Start();
            var waiter = new Thread(() =>
            {
                while (_showSignal.WaitOne()) Dispatcher.BeginInvoke(new Action(ShowRunningWindow));
            }) { IsBackground = true };
            waiter.Start();
        }
        SessionEnding += (_, _) => Exiting = true;

        Settings = Store.Load();
        XenonLauncher.Core.Loc.Set(Settings.Language ?? XenonLauncher.Core.Loc.Detect(System.Globalization.CultureInfo.CurrentUICulture));
        Translator.Install();

        // An unexpected error in one handler should not close the launcher: write it down and carry on.
        DispatcherUnhandledException += (_, args) =>
        {
            CrashLog.Write(args.Exception);
            args.Handled = true;
        };

        EventManager.RegisterClassHandler(typeof(System.Windows.Window), System.Windows.Input.Mouse.PreviewMouseMoveEvent, new System.Windows.Input.MouseEventHandler(OnMouseMoved));
        // Hovering a control focuses it, so the mouse and the controller share one highlight.
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.Button), System.Windows.Input.Mouse.MouseEnterEvent, new System.Windows.Input.MouseEventHandler(OnHoverFocus));
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.Primitives.ToggleButton), System.Windows.Input.Mouse.MouseEnterEvent, new System.Windows.Input.MouseEventHandler(OnHoverFocus));
        Downloads = new DownloadCenter();
        base.OnStartup(e);
        AccentTheme.Apply(Settings.AccentColor);
        Sfx.Warm(); // ready before the first achievement
        AppUpdater.CleanOldInstallers();
        ArtSlimmer.RunSoon(LibraryService.ArtCacheDir, 45000); // the pictures folder is made lighter in the background, a while after the start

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

    // The hover only takes the focus when the mouse really moved: when the page changes under a resting cursor, WPF still reports
    // "mouse enter" for the tile that landed there, which stole the focus from the controller and made the selection jump.
    private static System.Windows.Point _lastMouse;
    private static long _mouseMovedAt = long.MinValue;

    private static void OnMouseMoved(object sender, System.Windows.Input.MouseEventArgs e)
    {
        var at = e.GetPosition((System.Windows.IInputElement)sender);
        if (Math.Abs(at.X - _lastMouse.X) < 2 && Math.Abs(at.Y - _lastMouse.Y) < 2) return;
        _lastMouse = at;
        _mouseMovedAt = Environment.TickCount64;
    }

    private static void OnHoverFocus(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (Environment.TickCount64 - _mouseMovedAt > 400) return;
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
