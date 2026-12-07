using System.Runtime.InteropServices;

namespace XenonLauncher.App;

/// <summary>Brings the launcher back in front of everything (for example when a game closes).</summary>
internal static class WindowFront
{
    /// <param name="attachInput">False when the window in front belongs to a frozen game: joining the input queue of a thread that never runs blocks this one.</param>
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
