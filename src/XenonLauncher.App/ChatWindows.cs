using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace XenonLauncher.App;

/// <summary>Finds, sizes and types into the Steam chat window (it belongs to the Steam client, not to the launcher).</summary>
internal static class ChatWindows
{
    private delegate bool EnumProc(IntPtr window, IntPtr param);

    /// <summary>Every visible, titled top-level window of the Steam client right now.</summary>
    public static Dictionary<IntPtr, string> SteamWindows()
    {
        var found = new Dictionary<IntPtr, string>();
        EnumWindows((window, _) =>
        {
            try
            {
                if (!IsWindowVisible(window)) return true;
                var length = GetWindowTextLength(window);
                if (length <= 0) return true;
                GetWindowThreadProcessId(window, out var pid);
                using var process = Process.GetProcessById((int)pid);
                var name = process.ProcessName;
                if (!name.Equals("steam", StringComparison.OrdinalIgnoreCase) && !name.Equals("steamwebhelper", StringComparison.OrdinalIgnoreCase)) return true;
                var text = new StringBuilder(length + 1);
                GetWindowText(window, text, text.Capacity);
                found[window] = text.ToString();
            }
            catch (Exception) { /* a window that closes while we look is simply skipped */ }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>The chat window of a friend: the one titled with the name, otherwise a Steam window that was not there before.</summary>
    public static IntPtr FindChat(IReadOnlyDictionary<IntPtr, string> before, string friendName)
    {
        var now = SteamWindows();
        foreach (var (window, title) in now)
            if (title.Contains(friendName, StringComparison.CurrentCultureIgnoreCase)) return window;
        foreach (var (window, title) in now)
            if (!before.ContainsKey(window) && !title.Equals("Steam", StringComparison.OrdinalIgnoreCase)) return window;
        return IntPtr.Zero;
    }

    public static string Describe(IReadOnlyDictionary<IntPtr, string> windows) =>
        windows.Count == 0 ? "nenhuma janela da Steam" : string.Join(" | ", windows.Select(w => $"\"{w.Value}\""));

    /// <summary>The window in front when it belongs to the Steam client (Steam may show the chat in a window whose title has no friend name).</summary>
    public static IntPtr ForegroundSteam(out string title)
    {
        title = "";
        try
        {
            var window = GetForegroundWindow();
            if (window == IntPtr.Zero) return IntPtr.Zero;
            GetWindowThreadProcessId(window, out var pid);
            using var process = Process.GetProcessById((int)pid);
            if (!process.ProcessName.StartsWith("steam", StringComparison.OrdinalIgnoreCase)) return IntPtr.Zero;
            var text = new StringBuilder(256);
            GetWindowText(window, text, text.Capacity);
            title = text.ToString();
            return window;
        }
        catch (Exception) { return IntPtr.Zero; }
    }

    public static bool Exists(IntPtr window) => IsWindow(window);
    public static bool IsInFront(IntPtr window) => GetForegroundWindow() == window;
    public static void Maximize(IntPtr window) => ShowWindow(window, 3 /* SW_MAXIMIZE */);
    public static void Close(IntPtr window) => PostMessage(window, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);

    /// <summary>The usable area (pixels) of the screen the window is on.</summary>
    public static (int X, int Y, int Width, int Height) WorkArea(IntPtr window)
    {
        var monitor = MonitorFromWindow(window, 2 /* nearest */);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return (0, 0, 1920, 1080);
        return (info.Work.Left, info.Work.Top, info.Work.Right - info.Work.Left, info.Work.Bottom - info.Work.Top);
    }

    /// <summary>Un-maximizes the chat and puts it in the given area (pixels).</summary>
    public static void Place(IntPtr window, int x, int y, int width, int height)
    {
        ShowWindow(window, 9 /* SW_RESTORE */);
        SetWindowPos(window, IntPtr.Zero, x, y, width, height, 0x0004 | 0x0010 /* no z-order change, no activate */);
    }

    /// <summary>Clicks at a screen point (pixels) and puts the cursor back where it was: gives the keyboard focus to the chat's text box.</summary>
    public static void Click(int x, int y)
    {
        GetCursorPos(out var old);
        SetCursorPos(x, y);
        mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
        SetCursorPos(old.X, old.Y);
    }

    public static (int X, int Y, int Width, int Height) Bounds(IntPtr window)
    {
        GetWindowRect(window, out var r);
        return (r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }

    public static void PlaceKeyboard(IntPtr window, int x, int y, int width, int height) =>
        SetWindowPos(window, new IntPtr(-1) /* topmost */, x, y, width, height, 0x0010 | 0x0040 /* no activate, show */);

    public static void NoActivate(IntPtr window)
    {
        var style = GetWindowLongPtr(window, -20);
        SetWindowLongPtr(window, -20, new IntPtr(style.ToInt64() | 0x08000000 /* NOACTIVATE */ | 0x00000080 /* TOOLWINDOW */));
    }

    public static double Scale(IntPtr window)
    {
        try { var dpi = GetDpiForWindow(window); return dpi > 0 ? dpi / 96.0 : 1.0; }
        catch (EntryPointNotFoundException) { return 1.0; }
    }

    /// <summary>Types text into the window in front (the chat) as if it came from a real keyboard.</summary>
    public static void TypeText(string text)
    {
        foreach (var ch in text)
        {
            Send(Unicode(ch, false), Unicode(ch, true));
        }
    }

    /// <summary>Presses a virtual key (8 = backspace, 13 = enter).</summary>
    public static void PressKey(ushort virtualKey) => Send(Key(virtualKey, false), Key(virtualKey, true));

    private static Input Unicode(char ch, bool up) => new()
    {
        Type = 1,
        Data = new InputData { Key = new KeyInput { Scan = ch, Flags = 0x0004 | (up ? 0x0002u : 0) } },
    };

    private static Input Key(ushort vk, bool up) => new()
    {
        Type = 1,
        Data = new InputData { Key = new KeyInput { Vk = vk, Flags = up ? 0x0002u : 0 } },
    };

    private static void Send(params Input[] inputs) => SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());

    [StructLayout(LayoutKind.Sequential)] private struct Input { public uint Type; public InputData Data; }
    [StructLayout(LayoutKind.Explicit)] private struct InputData { [FieldOffset(0)] public MouseInput Mouse; [FieldOffset(0)] public KeyInput Key; }
    [StructLayout(LayoutKind.Sequential)] private struct MouseInput { public int Dx, Dy; public uint Data, Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct KeyInput { public ushort Vk, Scan; public uint Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Rect Monitor; public Rect Work; public uint Flags; }

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool EnumWindows(EnumProc callback, IntPtr param);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern int GetWindowTextLength(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetCursorPos(out Point p);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
}
