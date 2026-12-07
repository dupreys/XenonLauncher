using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace XenonLauncher.App;

/// <summary>Icon in the notification area (system tray): click opens the launcher, right click shows the menu. Plain Win32, no extra libraries.</summary>
internal sealed class TrayIcon : IDisposable
{
    private const int CallbackMessage = 0x8001; // WM_APP + 1
    private const int Open = 1, Fullscreen = 2, Quit = 3;

    private readonly HwndSource _source;
    private readonly uint _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly string _tip;
    private IntPtr _icon;
    private bool _added;

    public event Action? OpenRequested;
    public event Action? FullscreenRequested;
    public event Action? ExitRequested;

    public TrayIcon(string tip)
    {
        _tip = tip;
        // a window that only receives messages (it is never shown)
        _source = new HwndSource(new HwndSourceParameters("XenonTray") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
        _source.AddHook(Hook);
        _icon = LoadAppIcon();
        Add();
    }

    private static IntPtr LoadAppIcon()
    {
        var icon = IntPtr.Zero;
        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe)) icon = ExtractIcon(GetModuleHandle(null), exe, 0);
        }
        catch (Exception) { }
        return icon.ToInt64() > 1 ? icon : LoadIcon(IntPtr.Zero, new IntPtr(32512)); // the default application icon
    }

    private void Add()
    {
        var data = Data(0x1 | 0x2 | 0x4);
        _added = Shell_NotifyIcon(0 /* add */, ref data);
    }

    private NotifyIconData Data(uint flags) => new()
    {
        cbSize = Marshal.SizeOf<NotifyIconData>(),
        hWnd = _source.Handle,
        uID = 1,
        uFlags = flags,
        uCallbackMessage = CallbackMessage,
        hIcon = _icon,
        szTip = _tip,
        szInfo = "",
        szInfoTitle = "",
    };

    /// <summary>A balloon message from the icon ("still running in the tray").</summary>
    public void Notify(string title, string text)
    {
        if (!_added) return;
        var data = Data(0x10 /* info */);
        data.szInfoTitle = title;
        data.szInfo = text;
        data.dwInfoFlags = 1; // information icon
        Shell_NotifyIcon(1 /* modify */, ref data);
    }

    private IntPtr Hook(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == CallbackMessage)
        {
            handled = true;
            switch ((int)(lParam.ToInt64() & 0xFFFF))
            {
                case 0x0202: OpenRequested?.Invoke(); break; // left button up
                case 0x0205: ShowMenu(); break; // right button up
            }
        }
        else if (message == _taskbarCreated && message != 0) Add(); // Explorer restarted: the icon comes back
        return IntPtr.Zero;
    }

    private void ShowMenu()
    {
        var menu = CreatePopupMenu();
        if (menu == IntPtr.Zero) return;
        try
        {
            AppendMenu(menu, 0, Open, "Abrir o XenonLauncher");
            if (ModeSwitch.Available) AppendMenu(menu, 0, Fullscreen, "Modo tela cheia");
            AppendMenu(menu, 0x800 /* separator */, 0, null);
            AppendMenu(menu, 0, Quit, "Sair do XenonLauncher");
            GetCursorPos(out var point);
            SetForegroundWindow(_source.Handle); // without this the menu would not close when clicking elsewhere
            var command = TrackPopupMenuEx(menu, 0x0100 | 0x0002 | 0x0020 /* return the command, right button, above the cursor */, point.X, point.Y, _source.Handle, IntPtr.Zero);
            PostMessage(_source.Handle, 0, IntPtr.Zero, IntPtr.Zero);
            switch (command)
            {
                case Open: OpenRequested?.Invoke(); break;
                case Fullscreen: FullscreenRequested?.Invoke(); break;
                case Quit: ExitRequested?.Invoke(); break;
            }
        }
        finally { DestroyMenu(menu); }
    }

    public void Dispose()
    {
        if (_added)
        {
            var data = Data(0);
            Shell_NotifyIcon(2 /* delete */, ref data);
            _added = false;
        }
        _source.RemoveHook(Hook);
        _source.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(uint message, ref NotifyIconData data);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr ExtractIcon(IntPtr instance, string file, int index);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? module);
    [DllImport("user32.dll")] private static extern IntPtr LoadIcon(IntPtr instance, IntPtr name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(IntPtr menu, uint flags, nuint id, string? text);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern int TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr window, IntPtr parameters);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
