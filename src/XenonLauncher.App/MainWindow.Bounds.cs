using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace XenonLauncher.App;

// The maximized window must always cover exactly the screen. When the screen changes under it (a game changing the resolution,
// Windows switching to the Xbox full-screen mode and hiding the taskbar, a different monitor or scale), Windows can leave it
// misplaced and a white strip shows. The window listens for those changes, compares where it is with where it should be and
// maximizes it again until they match.
public partial class MainWindow
{
    private const int WM_DISPLAYCHANGE = 0x007E, WM_SETTINGCHANGE = 0x001A, WM_DPICHANGED = 0x02E0, WM_GETMINMAXINFO = 0x0024;
    private readonly DispatcherTimer _boundsTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private int _boundsTries;
    private static readonly int _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int RegisterWindowMessage(string name);

    [StructLayout(LayoutKind.Sequential)] private struct ScreenRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public ScreenRect Monitor, Work; public int Flags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo { public int ReservedX, ReservedY, MaxSizeX, MaxSizeY, MaxPosX, MaxPosY, MinTrackX, MinTrackY, MaxTrackX, MaxTrackY; }

    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out ScreenRect rect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    private void HookWindowBounds()
    {
        _boundsTimer.Tick += (_, _) => CheckWindowBounds();
        Activated += (_, _) => UpdateTopmost(raise: true);
        Deactivated += (_, _) => Dispatcher.BeginInvoke(new Action(() => UpdateTopmost(raise: false)), DispatcherPriority.Background);
        _clock.Tick += (_, _) => UpdateTopmost(raise: false);
        RestoreTaskbar(); // an earlier run that ended badly may have left it hidden
        AppDomain.CurrentDomain.ProcessExit += (_, _) => RestoreTaskbar();
        // This runs after the window exists (SourceInitialized has already happened), so the hook is added right away.
        if (PresentationSource.FromVisual(this) is HwndSource source) source.AddHook(BoundsHook);
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal; // the launcher is never "maximized": it is a full-screen window
            else if (WindowState == WindowState.Normal) ScheduleBoundsCheck();
        };
    }

    /// <summary>Called while the window is being created, before it is shown: no frame, exactly over the monitor, like a game's borderless full screen.</summary>
    private void PrepareFullscreen() => SourceInitialized += (_, _) => ApplyFullscreen();

    private IntPtr BoundsHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg is WM_DISPLAYCHANGE or WM_DPICHANGED) ScheduleBoundsCheck();
        if (msg == _taskbarCreated) { _markedFullscreen = null; _taskbarList = null; Dispatcher.BeginInvoke(new Action(() => UpdateTopmost(raise: true))); }
        if (msg == WM_GETMINMAXINFO)
        {
            // Where a maximized window goes is decided here, from the monitor it is on right now, so it can never be misplaced.
            var monitor = MonitorFromWindow(hwnd, 2);
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info))
            {
                var mm = Marshal.PtrToStructure<MinMaxInfo>(lParam);
                // The whole monitor, not the work area: a borderless window that covers the screen is a full-screen window for Windows,
                // which then hides the taskbar by itself (the work area left the taskbar showing and fighting for the front).
                mm.MaxPosX = 0;
                mm.MaxPosY = 0;
                mm.MaxSizeX = info.Monitor.Right - info.Monitor.Left;
                mm.MaxSizeY = info.Monitor.Bottom - info.Monitor.Top;
                mm.MaxTrackX = mm.MaxSizeX;
                mm.MaxTrackY = mm.MaxSizeY;
                Marshal.StructureToPtr(mm, lParam, true);
            }
        }
        return IntPtr.Zero;
    }

    /// <summary>Checks the window a moment after the change (Windows needs a little time to settle), and again if it is still wrong.</summary>
    private void ScheduleBoundsCheck()
    {
        _boundsTries = 0;
        _boundsTimer.Stop();
        _boundsTimer.Start();
    }

    private void CheckWindowBounds()
    {
        _boundsTimer.Stop();
        if (!IsLoaded || WindowState == WindowState.Minimized) return;
        if (!BoundsMatch())
        {
            RefreshWindowBounds();
            if (++_boundsTries < 4) { _boundsTimer.Interval = TimeSpan.FromMilliseconds(700); _boundsTimer.Start(); return; }
        }
        _boundsTimer.Interval = TimeSpan.FromMilliseconds(400);
    }

    private bool BoundsMatch()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var r)) return true;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref info)) return true;
        var target = info.Monitor;
        const int tolerance = 3;
        return Math.Abs(r.Left - target.Left) <= tolerance && Math.Abs(r.Top - target.Top) <= tolerance
            && Math.Abs(r.Right - target.Right) <= tolerance && Math.Abs(r.Bottom - target.Bottom) <= tolerance;
    }

    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr hWnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(IntPtr hWnd, int index, int value);

    /// <summary>
    /// A game-like full screen: a plain popup window (no caption, no resize frame, no maximize state) whose rectangle is the whole monitor.
    /// That is what makes Windows treat it as a full-screen app and keep the taskbar and everything else behind it.
    /// </summary>
    private void ApplyFullscreen()
    {
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        if (hwnd == IntPtr.Zero) return;
        const int GwlStyle = -16;
        const int Frame = 0x00C00000 | 0x00040000 | 0x00080000 | 0x00010000 | 0x00020000; // caption, thick frame, system menu, maximize/minimize boxes
        var style = GetWindowLong(hwnd, GwlStyle);
        var cleaned = style & ~Frame;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref info)) return;
        const uint NoZOrder = 0x0004, NoActivate = 0x0010, FrameChanged = 0x0020;
        var flags = NoZOrder | NoActivate;
        if (cleaned != style) { SetWindowLong(hwnd, GwlStyle, cleaned); flags |= FrameChanged; }
        else if (BoundsMatch()) return; // already right: touching it again would only make it blink
        SetWindowPos(hwnd, IntPtr.Zero, info.Monitor.Left, info.Monitor.Top, info.Monitor.Right - info.Monitor.Left, info.Monitor.Bottom - info.Monitor.Top, flags);
    }

    /// <summary>Puts the window exactly over the monitor again (a resolution change, coming back from a game, a different monitor).</summary>
    private void RefreshWindowBounds()
    {
        if (WindowState == WindowState.Minimized) return;
        if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
        ApplyFullscreen();
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder name, int max);

    /// <summary>
    /// The launcher is a full-screen shell: while it is the active window (or the taskbar itself is, for a moment) and no game is running,
    /// it stays above the taskbar, so the taskbar neither shows over it nor fights it for the front. In front of anything else it steps back.
    /// </summary>
    private void UpdateTopmost(bool raise)
    {
        if (!IsLoaded) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        var front = GetForegroundWindow();
        var name = new System.Text.StringBuilder(64);
        if (front != IntPtr.Zero && front != hwnd) GetClassName(front, name, name.Capacity);
        var cls = name.ToString();
        var wanted = _runs.Count == 0 && WindowState != WindowState.Minimized
            && (front == hwnd || cls is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd");
        if (wanted && (raise || !Topmost)) { Topmost = false; Topmost = true; }
        else if (!wanted && Topmost) Topmost = false;
        MarkFullscreen(hwnd, wanted);
    }

    // Hiding the taskbar windows by force left their shadow on screen, so that idea was dropped; this only gives the taskbar back
    // when an earlier build left it hidden.
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? title);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);

    private bool _taskbarHidden;

    private static IEnumerable<IntPtr> TaskbarWindows()
    {
        var main = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null);
        if (main != IntPtr.Zero) yield return main;
        var other = IntPtr.Zero;
        while ((other = FindWindowEx(IntPtr.Zero, other, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero) yield return other;
    }

    private void SetTaskbarHidden(bool hide)
    {
        if (XboxMode.Active) return; // the Xbox full-screen experience already takes care of it
        if (!hide && !_taskbarHidden) return;
        foreach (var window in TaskbarWindows())
        {
            if (hide) { if (IsWindowVisible(window)) ShowWindow(window, 0 /* SW_HIDE */); }
            else ShowWindow(window, 8 /* SW_SHOWNA */);
        }
        _taskbarHidden = hide;
    }

    /// <summary>Gives the taskbar back (closing, a crash of an earlier run that left it hidden).</summary>
    internal void RestoreTaskbar()
    {
        _taskbarHidden = true;
        SetTaskbarHidden(false);
    }

    // The documented way to tell the shell "this window is a full-screen one": Windows then hides the taskbar while it is in front.
    [ComImport, Guid("602D4995-B13A-429b-A66E-1935E44F4317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList2
    {
        void HrInit();
        void AddTab(IntPtr hwnd);
        void DeleteTab(IntPtr hwnd);
        void ActivateTab(IntPtr hwnd);
        void SetActiveAlt(IntPtr hwnd);
        void MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
    }

    [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090"), ClassInterface(ClassInterfaceType.None)]
    private class TaskbarListClass { }

    private ITaskbarList2? _taskbarList;
    private bool? _markedFullscreen;

    private void MarkFullscreen(IntPtr hwnd, bool on)
    {
        if (_markedFullscreen == on) return;
        try
        {
            if (_taskbarList is null)
            {
                _taskbarList = (ITaskbarList2)new TaskbarListClass();
                _taskbarList.HrInit();
            }
            _taskbarList.MarkFullscreenWindow(hwnd, on);
            _markedFullscreen = on;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException) { _taskbarList = null; }
    }
}
