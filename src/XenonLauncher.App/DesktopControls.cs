using System.Diagnostics;
using System.Runtime.InteropServices;

namespace XenonLauncher.App;

/// <summary>
/// The controller as a mouse and keyboard, for anything that is not the launcher's own screens (a Steam window, an installer, a browser...).
/// Select + R3 turns it on and off, anywhere. Left stick moves the cursor (LT slows it), right stick scrolls, A is the left click (hold to drag),
/// B the right click, X the on-screen keyboard, Y Enter, the D-pad the arrow keys, LB/RB back/forward, Start the Windows key.
/// While it is on the launcher's own controller navigation is paused.
/// </summary>
internal sealed class DesktopControls
{
    private const float Dead = 0.18f;
    private readonly Gamepad _pad;
    private long _last;
    private float _fx, _fy, _wheel, _hwheel;
    private bool _leftDown, _rightDown, _select;
    private PointerOverlay? _pointer;

    public DesktopControls(Gamepad pad)
    {
        _pad = pad;
        pad.MouseComboPressed += Toggle;
        pad.Polled += OnPolled;
        pad.ButtonPressed += OnButton;
    }

    public bool Active { get; private set; }

    // Start, Search, the notification centre, the Xbox app and Game Bar read the controller by themselves: while one of them is in front the
    // left stick, the D-pad, A and B are left to Windows (acting on them too would click and move twice). The pointer still follows the real mouse.
    private long _overlayAt;
    private bool _overlay;

    private bool SystemOverlayInFront()
    {
        var now = Environment.TickCount64;
        if (now - _overlayAt < 250) return _overlay; // asking Windows for the front window's process every poll would be wasteful
        _overlayAt = now;
        var overlay = WindowFront.ForegroundIsSystemOverlay(out var what);
        if (overlay != _overlay)
        {
            _overlay = overlay;
            XboxMode.Note(overlay ? $"Modo mouse: janela do sistema na frente ({what}); o analógico, o direcional, A e B ficam com o Windows." : "Modo mouse: de volta ao controle total.");
            if (overlay) { ReleaseButtons(); _fx = _fy = 0; }
        }
        return _overlay;
    }

    /// <summary>Raised with the new state after Select + R3.</summary>
    public event Action<bool>? Changed;

    public void Toggle()
    {
        Active = !Active;
        _pad.StickAsDpad = !Active;
        _last = 0; _fx = _fy = _wheel = _hwheel = 0;
        BackgroundPad.Pin(true); // the combo must be heard over any window, so the controller is always read in the background
        if (Active)
        {
            // the pointer starts in the middle of the screen, drawn by us so it shows even where Windows hides it
            SetCursorPos(GetSystemMetrics(0) / 2, GetSystemMetrics(1) / 2);
            Nudge(1); Nudge(-1); // a tiny move wakes a hidden pointer
            _pointer ??= new PointerOverlay();
            _pointer.Show();
            if (GetCursorPos(out var at)) _pointer.MoveTo(at.X, at.Y);
        }
        else
        {
            ReleaseButtons();
            _pointer?.Hide();
        }
        Changed?.Invoke(Active);
    }

    private void ReleaseButtons()
    {
        if (_leftDown) { Mouse(0x0004); _leftDown = false; }
        if (_rightDown) { Mouse(0x0010); _rightDown = false; }
    }

    private void OnPolled(PadSnapshot s)
    {
        _select = s.Select;
        if (!Active) return;
        if (GetCursorPos(out var shown)) _pointer?.MoveTo(shown.X, shown.Y); // follows the real mouse too
        if (SystemOverlayInFront()) { _last = 0; return; }
        var now = Environment.TickCount64;
        var dt = _last == 0 ? 0.03f : Math.Min(0.1f, (now - _last) / 1000f);
        _last = now;

        // cursor
        var mag = MathF.Sqrt(s.LX * s.LX + s.LY * s.LY);
        if (mag > Dead && GetCursorPos(out var p))
        {
            var n = Math.Min(1f, (mag - Dead) / (1 - Dead));
            var speed = (250f + 1900f * n * n) * (s.LeftTrigger ? 0.3f : 1f);
            _fx += s.LX / mag * speed * dt;
            _fy += -s.LY / mag * speed * dt;
            var mx = (int)_fx; var my = (int)_fy;
            _fx -= mx; _fy -= my;
            if (mx != 0 || my != 0) { SetCursorPos(p.X + mx, p.Y + my); _pointer?.MoveTo(p.X + mx, p.Y + my); }
        }

        // scroll
        _wheel += Math.Abs(s.RY) > 0.25f ? s.RY * 1100f * dt : 0;
        _hwheel += Math.Abs(s.RX) > 0.25f ? s.RX * 1100f * dt : 0;
        if (Math.Abs(_wheel) >= 1) { var d = (int)_wheel; _wheel -= d; Mouse(0x0800u, d); }
        if (Math.Abs(_hwheel) >= 1) { var d = (int)_hwheel; _hwheel -= d; Mouse(0x1000u, d); }

        // clicks
        if (s.A != _leftDown) { Mouse(s.A ? 0x0002u : 0x0004u); _leftDown = s.A; }
        if (s.B != _rightDown) { Mouse(s.B ? 0x0008u : 0x0010u); _rightDown = s.B; }
    }

    private void OnButton(GamepadButton button)
    {
        if (!Active) return;
        if (button is GamepadButton.Up or GamepadButton.Down or GamepadButton.Left or GamepadButton.Right && SystemOverlayInFront()) return;
        switch (button)
        {
            case GamepadButton.Up: Key(0x26, true); break;
            case GamepadButton.Down: Key(0x28, true); break;
            case GamepadButton.Left: Key(0x25, true); break;
            case GamepadButton.Right: Key(0x27, true); break;
            case GamepadButton.Y: Key(0x0D, false); break;
            case GamepadButton.LeftShoulder: Chord(0x12, 0x25); break;
            case GamepadButton.RightShoulder: Chord(0x12, 0x27); break;
            case GamepadButton.Start: if (!_select) Key(0x5B, false); break;
            case GamepadButton.X: ToggleKeyboard(); break;
        }
    }

    private static void ToggleKeyboard()
    {
        try
        {
            var open = Process.GetProcessesByName("osk");
            if (open.Length > 0) { foreach (var p in open) { try { p.Kill(); } catch (Exception) { } p.Dispose(); } return; }
            Process.Start(new ProcessStartInfo("osk.exe") { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    // ---- SendInput ------------------------------------------------------------------------

    private static void Nudge(int dx)
    {
        var input = new INPUT { type = 0, u = new INPUT_UNION { mi = new MOUSEINPUT { dx = dx, dwFlags = 0x0001 } } };
        SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    private static void Mouse(uint flags, int data = 0)
    {
        var input = new INPUT { type = 0, u = new INPUT_UNION { mi = new MOUSEINPUT { dwFlags = flags, mouseData = unchecked((uint)data) } } };
        SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    private static INPUT KeyInput(ushort vk, bool up, bool extended) => new()
    {
        type = 1,
        u = new INPUT_UNION { ki = new KEYBDINPUT { wVk = vk, dwFlags = (up ? 2u : 0u) | (extended ? 1u : 0u) } },
    };

    private static void Key(ushort vk, bool extended) =>
        SendInput(2, new[] { KeyInput(vk, false, extended), KeyInput(vk, true, extended) }, Marshal.SizeOf<INPUT>());

    private static void Chord(ushort modifier, ushort vk) =>
        SendInput(4, new[] { KeyInput(modifier, false, false), KeyInput(vk, false, true), KeyInput(vk, true, true), KeyInput(modifier, true, false) }, Marshal.SizeOf<INPUT>());

    [StructLayout(LayoutKind.Sequential)] private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)] private struct INPUT_UNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint type; public INPUT_UNION u; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
}
