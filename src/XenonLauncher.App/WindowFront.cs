using System.Runtime.InteropServices;

namespace XenonLauncher.App;

/// <summary>Brings the launcher back in front of everything (for example when a game closes).</summary>
internal static class WindowFront
{
    /// <param name="attachInput">False when the window in front belongs to a frozen game: joining the input queue of a thread that never runs blocks this one.</param>
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [System.Runtime.InteropServices.DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);

    /// <summary>Puts the window back above everything (a game that goes full screen later takes the top place) without activating it.</summary>
    public static void KeepOnTop(IntPtr window)
    {
        if (window == IntPtr.Zero) return;
        SetWindowPos(window, new IntPtr(-1) /* HWND_TOPMOST */, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0040); // NOSIZE | NOMOVE | NOACTIVATE | SHOWWINDOW
    }

    /// <summary>
    /// 3 = a game runs in real (exclusive) full screen: no window of another program can be drawn over it, so the overlays cannot show;
    /// 2 = busy / a full-screen window that is composed by Windows (borderless, optimised full screen): overlays work. -1 = unknown.
    /// </summary>
    public static int FullscreenState() => SHQueryUserNotificationState(out var state) == 0 ? state : -1;

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, System.Text.StringBuilder text, int max);

    /// <summary>
    /// The window in front is the Windows task view / Alt+Tab, the Start or search panel, the Xbox app or the Game Bar: the person opened it on purpose
    /// (the Xbox mode's "open apps" shortcut), so the launcher must not take the screen back when a button is pressed. Returns a short description for the log.
    /// </summary>
    public static bool ForegroundIsSystemOverlay(out string what)
    {
        what = "";
        var front = GetForegroundWindow();
        if (front == IntPtr.Zero) return false;
        var text = new System.Text.StringBuilder(128);
        GetClassName(front, text, text.Capacity);
        var className = text.ToString();
        var process = "";
        try
        {
            GetWindowThreadProcessId(front, out var pid);
            using var p = System.Diagnostics.Process.GetProcessById((int)pid);
            process = p.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        what = $"{className} / {process}";
        if (className is "XamlExplorerHostIslandWindow" or "MultitaskingViewFrame" or "TaskSwitcherWnd" or "ForegroundStaging" or "Windows.UI.Core.CoreWindow") return true;
        return process.Equals("SearchHost", StringComparison.OrdinalIgnoreCase) || process.Equals("StartMenuExperienceHost", StringComparison.OrdinalIgnoreCase)
            || process.Equals("GameBar", StringComparison.OrdinalIgnoreCase) || process.Equals("GameBarFTServer", StringComparison.OrdinalIgnoreCase)
            || process.StartsWith("Xbox", StringComparison.OrdinalIgnoreCase) || process.Equals("ShellExperienceHost", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// True when nothing of its own is in front: no window, the desktop, the taskbar or a notification (the only cases where the launcher should take
    /// the screen back when a controller button is pressed). Any other window (File Explorer, the task switcher, an app opened on purpose) keeps it.
    /// </summary>
    public static bool ForegroundIsShellOrNone(out string what)
    {
        what = "";
        var front = GetForegroundWindow();
        if (front == IntPtr.Zero) return true;
        var text = new System.Text.StringBuilder(128);
        GetClassName(front, text, text.Capacity);
        var className = text.ToString();
        var thread = GetWindowThreadProcessId(front, out var pid);
        what = className;
        try { using var p = System.Diagnostics.Process.GetProcessById((int)pid); what += " / " + p.ProcessName; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        if (pid == (uint)Environment.ProcessId) return true;
        return className is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Progman" or "WorkerW" or "NotifyIconOverflowWindow" or "TopLevelWindowForOverflowXamlIsland" or "TopLevelWindowForShell";
    }

    public static void BringToFront(IntPtr window, bool attachInput = true)
    {
        if (window == IntPtr.Zero) return;
        if (IsIconic(window)) ShowWindow(window, 9 /* SW_RESTORE */);

        // Windows only lets the program the user last used take the focus, so borrow the current front window's input first.
        var front = GetForegroundWindow();
        var frontThread = front == IntPtr.Zero ? 0 : GetWindowThreadProcessId(front, out _);
        var thisThread = GetCurrentThreadId();
        var attached = attachInput && frontThread != 0 && frontThread != thisThread && AttachThreadInput(thisThread, frontThread, true);
        try
        {
            BringWindowToTop(window);
            SetForegroundWindow(window);
        }
        finally
        {
            if (attached) AttachThreadInput(thisThread, frontThread, false);
        }

        if (GetForegroundWindow() != window)
        {
            keybd_event(0x12 /* Alt */, 0, 0, UIntPtr.Zero); // a key press makes Windows accept the switch
            keybd_event(0x12, 0, 2 /* key up */, UIntPtr.Zero);
            SetForegroundWindow(window);
        }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool BringWindowToTop(IntPtr window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
