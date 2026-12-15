using System.Runtime.InteropServices;

namespace XenonLauncher.App;

/// <summary>
/// Reads Xbox-compatible controllers while another window (the game) is in front. XInput only gives its input to the foreground app,
/// so with a game in front the launcher's own poller hears nothing. Raw Input with RIDEV_INPUTSINK does reach background windows: this
/// listens to the controller's HID reports and decodes them with the HID parser. Only XInput-compatible HID controllers ("IG_" in the
/// device path) are read, as their button order is the standard Xbox one. Ported from the way the Scarlett launcher does it.
/// </summary>
internal static class BackgroundPad
{
    internal readonly record struct Reading(
        bool A, bool B, bool X, bool Y, bool LeftShoulder, bool RightShoulder, bool View, bool Menu,
        bool Up, bool Down, bool Left, bool Right, bool LeftTrigger, bool RightTrigger,
        float LX = 0, float LY = 0, float RX = 0, float RY = 0, bool R3 = false)
    {
        // The D-pad fields are the hat only; the sticks come apart (up and right are positive) so the controller-as-mouse can use them.
        public bool Any => A || B || X || Y || LeftShoulder || RightShoulder || View || Menu || Up || Down || Left || Right || LeftTrigger || RightTrigger
            || R3 || Math.Abs(LX) > 0.2f || Math.Abs(LY) > 0.2f || Math.Abs(RX) > 0.2f || Math.Abs(RY) > 0.2f;
    }

    private static readonly object Lock = new();
    private static readonly Dictionary<IntPtr, Reading> Readings = new();
    private static readonly Dictionary<IntPtr, Device?> Devices = new();
    private static Thread? _thread;
    private static WndProc? _proc;
    private static IntPtr _window;
    private static volatile bool _active;
    private static bool _registered;

    /// <summary>On while a game runs (the controller is read in the background); off otherwise, so nothing is listened to.</summary>
    public static void SetActive(bool active) { _wanted = active; Apply(); }

    private static bool _wanted, _pinned;

    /// <summary>Kept on while the controller is the mouse (Select + R3): it works over any window, whoever asked for the listening.</summary>
    public static void Pin(bool pinned) { _pinned = pinned; Apply(); }

    private static void Apply()
    {
        var active = _wanted || _pinned;
        if (_active == active) return;
        _active = active;
        if (!active) lock (Lock) Readings.Clear();
        var window = Interlocked.CompareExchange(ref _window, IntPtr.Zero, IntPtr.Zero);
        if (window != IntPtr.Zero) PostMessage(window, UpdateRegistration, IntPtr.Zero, IntPtr.Zero);
        if (!active || _thread != null) return;
        _thread = new Thread(Run) { IsBackground = true, Name = "BackgroundPad" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    private static float Big(float a, float b) => Math.Abs(b) > Math.Abs(a) ? b : a;

    /// <summary>Every listened-to controller's latest state, combined.</summary>
    public static Reading Current
    {
        get
        {
            if (!_active) return default;
            lock (Lock)
            {
                Reading all = default;
                foreach (var r in Readings.Values)
                    all = new Reading(all.A | r.A, all.B | r.B, all.X | r.X, all.Y | r.Y, all.LeftShoulder | r.LeftShoulder, all.RightShoulder | r.RightShoulder,
                        all.View | r.View, all.Menu | r.Menu, all.Up | r.Up, all.Down | r.Down, all.Left | r.Left, all.Right | r.Right,
                        all.LeftTrigger | r.LeftTrigger, all.RightTrigger | r.RightTrigger,
                        Big(all.LX, r.LX), Big(all.LY, r.LY), Big(all.RX, r.RX), Big(all.RY, r.RY), all.R3 | r.R3);
                return all;
            }
        }
    }

    private static void Run()
    {
        try
        {
            _proc = WindowProc;
            var wc = new WNDCLASSEX { cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(), lpfnWndProc = _proc, lpszClassName = "XenonBackgroundPad", hInstance = GetModuleHandle(null) };
            RegisterClassEx(ref wc);
            var hwnd = CreateWindowEx(0, "XenonBackgroundPad", "", 0, 0, 0, 0, 0, new IntPtr(-3) /* HWND_MESSAGE */, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
            if (hwnd == IntPtr.Zero) { XboxMode.Note("Leitura do controle em segundo plano: não consegui criar a janela."); return; }
            Interlocked.Exchange(ref _window, hwnd);
            UpdateDevices(hwnd);
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
        }
        catch (Exception ex) { XboxMode.Note($"Leitura do controle em segundo plano falhou: {ex.Message}"); }
    }

    private static IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == UpdateRegistration) { UpdateDevices(hwnd); return IntPtr.Zero; }
        if (msg == 0x00FE /* WM_INPUT_DEVICE_CHANGE */ && wParam.ToInt64() == 2 /* GIDC_REMOVAL */)
        {
            lock (Lock)
            {
                Readings.Remove(lParam);
                if (Devices.Remove(lParam, out var device)) device?.Release();
            }
        }
        if (_active && msg == 0x00FF /* WM_INPUT */)
        {
            try { Read(lParam); } catch (Exception) { /* one bad report is not worth the thread */ }
        }
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private static void UpdateDevices(IntPtr hwnd)
    {
        var active = _active;
        if (active == _registered) return;
        var target = active ? hwnd : IntPtr.Zero;
        var flags = active ? RidevInputSink | 0x00002000 /* RIDEV_DEVNOTIFY */ : 0x00000001 /* RIDEV_REMOVE */;
        var devices = new[]
        {
            new RAWINPUTDEVICE { usUsagePage = 0x01, usUsage = 0x05, dwFlags = flags, hwndTarget = target }, // gamepad
            new RAWINPUTDEVICE { usUsagePage = 0x01, usUsage = 0x04, dwFlags = flags, hwndTarget = target }, // joystick
        };
        if (RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf<RAWINPUTDEVICE>()))
        {
            _registered = active;
            if (!active)
            {
                lock (Lock)
                {
                    foreach (var device in Devices.Values) device?.Release();
                    Devices.Clear();
                }
            }
            else XboxMode.Note("Leitura do controle em segundo plano ligada.");
        }
        else XboxMode.Note($"Leitura do controle em segundo plano: o registro falhou ({Marshal.GetLastWin32Error()}).");
    }

    private static void Read(IntPtr handle)
    {
        uint size = 0, header = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
        GetRawInputData(handle, RidInput, IntPtr.Zero, ref size, header);
        if (size == 0) return;
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (GetRawInputData(handle, RidInput, buffer, ref size, header) != size) return;
            var head = Marshal.PtrToStructure<RAWINPUTHEADER>(buffer);
            if (head.dwType != 2 /* RIM_TYPEHID */) return;
            if (DeviceFor(head.hDevice) is not { } device) return;

            var sizeHid = Marshal.ReadInt32(buffer, (int)header);
            var count = Marshal.ReadInt32(buffer, (int)header + 4);
            if (sizeHid <= 0 || count <= 0) return;
            var report = new byte[sizeHid];
            // The latest report is the last one in the batch.
            Marshal.Copy(buffer + (int)header + 8 + sizeHid * (count - 1), report, 0, sizeHid);
            var reading = device.Decode(report);
            lock (Lock)
            {
                if (!_active) return;
                Readings[head.hDevice] = reading;
            }
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static Device? DeviceFor(IntPtr handle)
    {
        lock (Lock)
            if (Devices.TryGetValue(handle, out var known)) return known;
        var device = Device.Open(handle);
        lock (Lock) Devices[handle] = device;
        return device;
    }

    /// <summary>One controller: its HID description (preparsed data) and where its hat switch is.</summary>
    private sealed class Device
    {
        private readonly IntPtr _preparsed;
        private readonly Dictionary<(ushort Page, ushort Usage), (ushort Link, int Min, int Max)> _values = new();
        private readonly ushort[] _usages = new ushort[32];
        private byte[] _report = Array.Empty<byte>();

        private Device(IntPtr preparsed) => _preparsed = preparsed;

        public void Release() => Marshal.FreeHGlobal(_preparsed);

        public static Device? Open(IntPtr handle)
        {
            uint length = 0;
            GetRawInputDeviceInfo(handle, RidiDeviceName, IntPtr.Zero, ref length);
            var name = Marshal.AllocHGlobal((int)length * 2 + 2);
            string path;
            try
            {
                GetRawInputDeviceInfo(handle, RidiDeviceName, name, ref length);
                path = Marshal.PtrToStringUni(name) ?? "";
            }
            finally { Marshal.FreeHGlobal(name); }
            if (!path.Contains("IG_", StringComparison.OrdinalIgnoreCase)) return null; // not an Xbox-compatible pad

            uint size = 0;
            GetRawInputDeviceInfo(handle, RidiPreparsedData, IntPtr.Zero, ref size);
            if (size == 0) return null;
            var preparsed = Marshal.AllocHGlobal((int)size);
            if (GetRawInputDeviceInfo(handle, RidiPreparsedData, preparsed, ref size) != size) { Marshal.FreeHGlobal(preparsed); return null; }

            var device = new Device(preparsed);
            var caps = new byte[64];
            if (HidP_GetCaps(preparsed, caps) == HidpStatusSuccess)
            {
                var valueCount = BitConverter.ToUInt16(caps, 48);
                var values = new byte[Math.Max(1, (int)valueCount) * 72];
                if (valueCount > 0 && HidP_GetValueCaps(0 /* input */, values, ref valueCount, preparsed) == HidpStatusSuccess)
                {
                    for (var i = 0; i < valueCount; i++)
                    {
                        var at = i * 72;
                        var page = BitConverter.ToUInt16(values, at);
                        var link = BitConverter.ToUInt16(values, at + 6);
                        var isRange = values[at + 12] != 0;
                        var first = BitConverter.ToUInt16(values, at + 56);
                        var last = isRange ? BitConverter.ToUInt16(values, at + 58) : first;
                        int min = BitConverter.ToInt32(values, at + 40), max = BitConverter.ToInt32(values, at + 44);
                        int bits = BitConverter.ToUInt16(values, at + 18);
                        if (max < min && bits is > 0 and < 32) max = (int)((1u << bits) - 1); // unsigned ranges declared as signed
                        for (var u = first; u <= last && u >= first; u++) device._values.TryAdd((page, u), (link, min, max));
                    }
                }
            }
            XboxMode.Note("Controle lido em segundo plano: " + path);
            return device;
        }

        public Reading Decode(byte[] report)
        {
            _report = report;
            bool a = false, b = false, x = false, y = false, lb = false, rb = false, view = false, menu = false, r3 = false;
            var count = (uint)_usages.Length;
            if (HidP_GetUsages(0, 0x09, 0, _usages, ref count, _preparsed, report, (uint)report.Length) == HidpStatusSuccess)
            {
                for (var i = 0; i < count; i++)
                {
                    switch (_usages[i])
                    {
                        case 1: a = true; break;
                        case 2: b = true; break;
                        case 3: x = true; break;
                        case 4: y = true; break;
                        case 5: lb = true; break;
                        case 6: rb = true; break;
                        case 7: view = true; break;
                        case 8: menu = true; break;
                        case 10: r3 = true; break;
                    }
                }
            }

            // D-pad: a hat switch, 0 = up, going clockwise in eighths; anything outside the range = centered.
            bool up = false, down = false, left = false, right = false;
            if (Value(0x39) is { } hatValue && hatValue.Value >= hatValue.Min && hatValue.Value <= hatValue.Max)
            {
                var direction = (hatValue.Value - hatValue.Min) * 8 / (hatValue.Max - hatValue.Min + 1);
                up = direction is 7 or 0 or 1;
                right = direction is 1 or 2 or 3;
                down = direction is 3 or 4 or 5;
                left = direction is 5 or 6 or 7;
            }

            // Left stick for the menu: HID Y grows downward.
            double sx = Axis(0x30), sy = Axis(0x31);
            double rx = Axis(0x33), ry = Axis(0x34);

            var (lt, rt) = Triggers();
            return new Reading(a, b, x, y, lb, rb, view, menu, up, down, left, right, lt > 0.5, rt > 0.5, (float)sx, (float)-sy, (float)rx, (float)-ry, r3);
        }

        private (int Value, int Min, int Max)? Value(ushort usage, ushort page = 0x01)
        {
            if (!_values.TryGetValue((page, usage), out var control)) return null;
            return HidP_GetUsageValue(0, page, control.Link, usage, out var value, _preparsed, _report, (uint)_report.Length) == HidpStatusSuccess
                ? ((int)value, control.Min, control.Max) : null;
        }

        private bool Has(ushort usage, ushort page = 0x01) => _values.ContainsKey((page, usage));

        private double Axis(ushort usage) => Value(usage) is { } v && v.Max > v.Min ? Math.Clamp((v.Value - v.Min) * 2.0 / (v.Max - v.Min) - 1, -1, 1) : 0;

        private double Trigger(ushort usage, ushort page = 0x01) => Value(usage, page) is { } v && v.Max > v.Min ? Math.Clamp((v.Value - v.Min) / (double)(v.Max - v.Min), 0, 1) : 0;

        // Triggers: some pads share one axis (Z) between them, others report them apart (Brake / Accelerator, or Z / Rz).
        private (double Left, double Right) Triggers()
        {
            if (Has(0xC5, 0x02) || Has(0xC4, 0x02)) return (Trigger(0xC5, 0x02), Trigger(0xC4, 0x02));
            if (Has(0x35)) return (Trigger(0x32), Trigger(0x35));
            var z = Axis(0x32);
            return (Math.Max(0, z), Math.Max(0, -z)); // Xbox pads: LT pushes the shared axis up, RT down (the log showed them swapped)
        }
    }

    private const uint RidevInputSink = 0x00000100, RidInput = 0x10000003, RidiDeviceName = 0x20000007, RidiPreparsedData = 0x20000005;
    private const uint UpdateRegistration = 0x8001;
    private const int HidpStatusSuccess = 0x00110000;

    private delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize, style;
        public WndProc lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName, lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE { public ushort usUsagePage, usUsage; public uint dwFlags; public IntPtr hwndTarget; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER { public uint dwType, dwSize; public IntPtr hDevice, wParam; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(uint exStyle, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);
    [DllImport("user32.dll")] private static extern uint GetRawInputData(IntPtr handle, uint command, IntPtr data, ref uint size, uint headerSize);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, IntPtr data, ref uint size);
    [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr preparsed, byte[] caps);
    [DllImport("hid.dll")] private static extern int HidP_GetValueCaps(int reportType, byte[] caps, ref ushort length, IntPtr preparsed);
    [DllImport("hid.dll")] private static extern int HidP_GetUsages(int reportType, ushort usagePage, ushort link, ushort[] usages, ref uint length, IntPtr preparsed, byte[] report, uint reportLength);
    [DllImport("hid.dll")] private static extern int HidP_GetUsageValue(int reportType, ushort usagePage, ushort link, ushort usage, out uint value, IntPtr preparsed, byte[] report, uint reportLength);
}
