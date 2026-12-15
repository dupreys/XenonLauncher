using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace XenonLauncher.App;

/// <summary>The whole state of the controller at one reading, with the sticks (-1..1, up and right are positive).</summary>
public readonly record struct PadSnapshot(float LX, float LY, float RX, float RY, bool A, bool B, bool X, bool Y, bool Start, bool Select, bool LeftShoulder, bool RightShoulder, bool LeftTrigger, bool RightTrigger, bool R3);

public enum GamepadButton { Up, Down, Left, Right, A, B, Y, X, Start, Select, LeftShoulder, RightShoulder, LeftTrigger, RightTrigger }

/// <summary>
/// Controller poller. Xbox controllers (and anything Steam Input shows as XInput) are read through XInput; when no
/// XInput controller is connected, PlayStation, Switch Pro and generic DirectInput gamepads are read through the
/// Windows multimedia joystick API instead. Raises edge-triggered events with auto-repeat for held directions.
/// </summary>
public sealed class Gamepad : IDisposable
{
    private const ushort DPadUp = 0x0001, DPadDown = 0x0002, DPadLeft = 0x0004, DPadRight = 0x0008;
    private const ushort StartBtn = 0x0010, SelectBtn = 0x0020, ABtn = 0x1000, BBtn = 0x2000, YBtn = 0x8000, XBtn = 0x4000, LbBtn = 0x0100, RbBtn = 0x0200;
    private const short StickDeadzone = 16000;
    private const byte TriggerThreshold = 100;

    private static readonly TimeSpan RepeatDelay = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan RepeatRate = TimeSpan.FromMilliseconds(110);

    private readonly DispatcherTimer _timer;
    private readonly Dictionary<GamepadButton, DateTime> _nextFire = new();
    private bool _xinputMissing;
    private int _joyScanCountdown;
    private int _xinputSlot = -1;
    private int _xinputScan;

    public Gamepad()
    {
        _timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) };
        _timer.Tick += (_, _) => Poll();
    }

    public event Action<GamepadButton>? ButtonPressed;

    /// <summary>Every reading (about 33 times a second), for the controller-as-mouse mode.</summary>
    public event Action<PadSnapshot>? Polled;

    /// <summary>Select + right stick click went down together.</summary>
    public event Action? MouseComboPressed;

    /// <summary>When false the left stick no longer acts as the D-pad (the mouse mode uses it to move the cursor).</summary>
    public bool StickAsDpad { get; set; } = true;

    private bool _mouseComboDown, _guideDown;

    /// <summary>True: the Xbox (Guide) button opens the in-game menu (raises <see cref="ComboHeld"/> at once) and Select + Start no longer does.</summary>
    public bool GuideShortcut { get; set; }

    /// <summary>Any controller button went down (used only to tell whether input reaches us while a game is in front).</summary>
    public event Action? Activity;

    /// <summary>Environment.TickCount64 of the last moment a button, direction or trigger was down (0: never).</summary>
    public long LastActivityTick { get; private set; }

    private bool _anyDown;
    private int _missed;
    private bool _leftTriggerDown, _rightTriggerDown;
    private long _bothNote;
    private string _loggedSource = "";

    /// <summary>Select + Start pressed together (works even when no window has focus).</summary>
    public event Action? ComboHeld;

    /// <summary>Select + B held together for two seconds: opens the launcher's menu over a running game.</summary>
    public event Action? MenuComboHeld;

    private static readonly TimeSpan MenuComboHold = TimeSpan.FromMilliseconds(2000);
    private DateTime? _menuComboStart;
    private bool _menuComboFired;

    private static readonly TimeSpan ComboHold = TimeSpan.Zero; // the in-game menu opens the moment Select + Start are down
    private DateTime? _comboStart;
    private bool _comboFired;

    // The slow calls (XInput and winmm, which can take milliseconds when a controller is not plugged in) run on their own thread; the
    // interface thread only picks up the latest reading, so scanning for a controller can never make the launcher stutter.
    private readonly object _gate = new();
    private Pad _latest;
    private bool _latestValid, _latestViaXInput;
    private Thread? _worker;
    private volatile bool _stop;

    public void Start()
    {
        _timer.Start();
        if (_worker is not null) return;
        _stop = false;
        _worker = new Thread(ReadLoop) { IsBackground = true, Name = "GamepadRead", Priority = ThreadPriority.AboveNormal };
        _worker.Start();
    }

    public void Dispose()
    {
        _timer.Stop();
        _stop = true;
    }

    private void ReadLoop()
    {
        while (!_stop)
        {
            try
            {
                var viaXInput = TryReadXInput(out var pad);
                var valid = viaXInput || TryReadJoystick(out pad);
                lock (_gate) { _latest = valid ? pad : default; _latestValid = valid; _latestViaXInput = viaXInput; }
            }
            catch (Exception) { /* a driver that misbehaves must not end the reading */ }
            Thread.Sleep(_backgroundMode ? 30 : 15);
        }
    }

    private volatile bool _backgroundMode;

    /// <summary>A game is in front and the launcher only waits for the Select + Start / Guide shortcut: the controller is read half as often (less CPU taken from the game).</summary>
    public void SetBackground(bool on)
    {
        if (_backgroundMode == on) return;
        _backgroundMode = on;
        _timer.Interval = TimeSpan.FromMilliseconds(on ? 60 : 30);
    }

    /// <summary>One reading of a controller, whatever API it came from.</summary>
    private struct Pad
    {
        public bool Up, Down, Left, Right, A, B, X, Y, Start, Select, LeftShoulder, RightShoulder, LeftTrigger, RightTrigger, R3, Guide;
        public float LX, LY, RX, RY;
        public byte LeftTriggerValue, RightTriggerValue; // XInput's analog values (0 when the pad is not read by XInput)
    }

    private void Poll()
    {
        Pad pad;
        bool viaXInput, valid;
        lock (_gate) { pad = _latest; valid = _latestValid; viaXInput = _latestViaXInput; }
        // With a game in front XInput hears nothing: the HID reports read in the background (BackgroundPad) are added.
        var background = BackgroundPad.Current;
        var source = !valid ? "" : viaXInput ? "XInput" : "joystick (winmm)";
        if (source != _loggedSource && source.Length > 0) { _loggedSource = source; XboxMode.Note("Controle lido por " + source + "."); }
        if (!valid)
        {
            if (!background.Any)
            {
                if (XboxMode.Active && ++_missed == 200) XboxMode.Log("Nenhum controle respondeu (XInput e joystick) nos primeiros segundos.");
                return;
            }
            pad = default;
        }
        if (background.Any)
        {
            pad.A |= background.A; pad.B |= background.B; pad.X |= background.X; pad.Y |= background.Y;
            pad.LeftShoulder |= background.LeftShoulder; pad.RightShoulder |= background.RightShoulder;
            pad.Select |= background.View; pad.Start |= background.Menu;
            pad.Up |= background.Up; pad.Down |= background.Down; pad.Left |= background.Left; pad.Right |= background.Right;
            if (StickAsDpad)
            {
                pad.Left |= background.LX < -0.55f; pad.Right |= background.LX > 0.55f;
                pad.Up |= background.LY > 0.55f; pad.Down |= background.LY < -0.55f;
            }
            pad.R3 |= background.R3;
            if (Math.Abs(pad.LX) < 0.05f && Math.Abs(pad.LY) < 0.05f) { pad.LX = background.LX; pad.LY = background.LY; }
            if (Math.Abs(pad.RX) < 0.05f && Math.Abs(pad.RY) < 0.05f) { pad.RX = background.RX; pad.RY = background.RY; }
            // XInput hears the triggers by itself; the HID reading of the same pad guesses them from a shared axis and made LT and RT arrive together.
            // It only fills in when XInput is not reading the pad.
            if (!(valid && viaXInput)) { pad.LeftTrigger |= background.LeftTrigger; pad.RightTrigger |= background.RightTrigger; }
            if (XboxMode.Active) XboxMode.LogOnce("bgpad", "Entrada do controle chegou pela leitura em segundo plano.");
        }
        if (XboxMode.Active)
        {
            XboxMode.LogOnce("pad", "Controle lido por " + (viaXInput ? "XInput" : "joystick (winmm)") + ".");
            if (pad.Select) XboxMode.LogOnce("select", "Botão Select/View recebido.");
            if (pad.Start) XboxMode.LogOnce("start", "Botão Start/Menu recebido.");
            if (pad.Select && pad.Start) XboxMode.LogOnce("both", "Select + Start juntos recebidos.");
        }

        // One finger on LT or RT must be one trigger. When both come as pressed at once, the one XInput says is more pressed wins; without that, neither
        // counts (one of the readings is wrong: they would cancel each other in the tabs).
        if (pad.LeftTrigger && pad.RightTrigger && !(_leftTriggerDown && _rightTriggerDown))
        {
            var left = pad.LeftTriggerValue; var right = pad.RightTriggerValue;
            if (Environment.TickCount64 - _bothNote > 1000)
            {
                _bothNote = Environment.TickCount64;
                XboxMode.Note($"LT e RT chegaram juntos (XInput LT={left} RT={right}; segundo plano LT={background.LeftTrigger} RT={background.RightTrigger}).");
            }
            if (left > right && left > TriggerThreshold) pad.RightTrigger = false;
            else if (right > left && right > TriggerThreshold) pad.LeftTrigger = false;
            else pad.LeftTrigger = pad.RightTrigger = false;
        }
        _leftTriggerDown = pad.LeftTrigger; _rightTriggerDown = pad.RightTrigger;

        var any = pad.A || pad.B || pad.X || pad.Y || pad.Start || pad.Select || pad.LeftShoulder || pad.RightShoulder || pad.Up || pad.Down || pad.Left || pad.Right;
        if (any || pad.LeftTrigger || pad.RightTrigger) LastActivityTick = Environment.TickCount64; // held counts too (the idle sleep reads it)
        if (any && !_anyDown) Activity?.Invoke();
        _anyDown = any;

        Update(GamepadButton.Up, pad.Up, repeat: true);
        Update(GamepadButton.Down, pad.Down, repeat: true);
        Update(GamepadButton.Left, pad.Left, repeat: true);
        Update(GamepadButton.Right, pad.Right, repeat: true);
        Update(GamepadButton.A, pad.A, repeat: false);
        Update(GamepadButton.B, pad.B, repeat: false);
        Update(GamepadButton.Y, pad.Y, repeat: false);
        Update(GamepadButton.X, pad.X, repeat: false);
        Update(GamepadButton.LeftShoulder, pad.LeftShoulder, repeat: false);
        Update(GamepadButton.RightShoulder, pad.RightShoulder, repeat: false);
        Update(GamepadButton.LeftTrigger, pad.LeftTrigger, repeat: false);
        Update(GamepadButton.RightTrigger, pad.RightTrigger, repeat: false);
        Update(GamepadButton.Start, pad.Start, repeat: false);
        Update(GamepadButton.Select, pad.Select, repeat: false);
        UpdateCombo(!GuideShortcut && pad.Select && pad.Start);
        if (GuideShortcut && pad.Guide && !_guideDown) ComboHeld?.Invoke();
        _guideDown = pad.Guide;
        var mouseCombo = pad.Select && pad.R3;
        if (mouseCombo && !_mouseComboDown) MouseComboPressed?.Invoke();
        _mouseComboDown = mouseCombo;
        Polled?.Invoke(new PadSnapshot(pad.LX, pad.LY, pad.RX, pad.RY, pad.A, pad.B, pad.X, pad.Y, pad.Start, pad.Select, pad.LeftShoulder, pad.RightShoulder, pad.LeftTrigger, pad.RightTrigger, pad.R3));
        UpdateMenuCombo(pad.Select && pad.B);
    }

    // ---- XInput --------------------------------------------------------------------------

    private bool TryReadXInput(out Pad pad)
    {
        pad = default;
        if (_xinputMissing) return false;

        XInputState state = default;
        var connected = false;
        try
        {
            // Asking an empty slot is slow (it can cost milliseconds, 33 times a second): the slot that answered is kept,
            // and the others are looked at about once a second.
            if (_xinputSlot >= 0)
            {
                connected = GetState((uint)_xinputSlot, out state) == 0;
                if (!connected) _xinputSlot = -1;
            }
            if (!connected && --_xinputScan <= 0)
            {
                _xinputScan = 33;
                for (uint i = 0; i < 4 && !connected; i++)
                    if (GetState(i, out state) == 0) { connected = true; _xinputSlot = (int)i; }
            }
        }
        catch (DllNotFoundException) { _xinputMissing = true; return false; } // XInput unavailable: joystick API only
        if (!connected) return false;

        var g = state.Gamepad;
        var stick = StickAsDpad;
        pad.Up = (g.Buttons & DPadUp) != 0 || (stick && g.ThumbLY > StickDeadzone);
        pad.Down = (g.Buttons & DPadDown) != 0 || (stick && g.ThumbLY < -StickDeadzone);
        pad.Left = (g.Buttons & DPadLeft) != 0 || (stick && g.ThumbLX < -StickDeadzone);
        pad.Right = (g.Buttons & DPadRight) != 0 || (stick && g.ThumbLX > StickDeadzone);
        pad.LX = g.ThumbLX / 32767f; pad.LY = g.ThumbLY / 32767f; pad.RX = g.ThumbRX / 32767f; pad.RY = g.ThumbRY / 32767f;
        pad.R3 = (g.Buttons & 0x0080) != 0;
        pad.Guide = (g.Buttons & 0x0400) != 0;
        pad.A = (g.Buttons & ABtn) != 0;
        pad.B = (g.Buttons & BBtn) != 0;
        pad.Y = (g.Buttons & YBtn) != 0;
        pad.X = (g.Buttons & XBtn) != 0;
        pad.LeftShoulder = (g.Buttons & LbBtn) != 0;
        pad.RightShoulder = (g.Buttons & RbBtn) != 0;
        pad.LeftTrigger = g.LeftTrigger > TriggerThreshold;
        pad.RightTrigger = g.RightTrigger > TriggerThreshold;
        pad.LeftTriggerValue = g.LeftTrigger; pad.RightTriggerValue = g.RightTrigger;
        pad.Start = (g.Buttons & StartBtn) != 0;
        pad.Select = (g.Buttons & SelectBtn) != 0;
        return true;
    }

    private bool _noExState;

    /// <summary>XInputGetStateEx (ordinal 100) is the only call that also reports the Guide button; plain XInputGetState if it is missing.</summary>
    private uint GetState(uint slot, out XInputState state)
    {
        if (!_noExState)
        {
            try { return XInputGetStateEx(slot, out state); }
            catch (EntryPointNotFoundException) { _noExState = true; }
        }
        return XInputGetState(slot, out state);
    }

    // ---- DirectInput-style controllers (PlayStation, Switch Pro, generic) via winmm ----------------

    private enum JoyLayout { Generic, GenericTriggers, PlayStation, Switch }

    private const int JoyIds = 4;
    private readonly JoyLayout?[] _joyLayout = new JoyLayout?[JoyIds]; // null = not a gamepad / not looked at yet
    private readonly bool[] _joyChecked = new bool[JoyIds];

    private bool TryReadJoystick(out Pad pad)
    {
        pad = default;

        // Devices that are not plugged in answer slowly; look for new ones only about once a second.
        var scanNew = --_joyScanCountdown <= 0;
        if (scanNew) _joyScanCountdown = 33;

        for (uint id = 0; id < JoyIds; id++)
        {
            if (!_joyChecked[id] && !scanNew) continue;

            var info = new JoyInfoEx { Size = (uint)Marshal.SizeOf<JoyInfoEx>(), Flags = 0xFF };
            uint result;
            try { result = joyGetPosEx(id, ref info); }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return false; }

            if (result != 0)
            {
                _joyChecked[id] = false;
                _joyLayout[id] = null;
                continue;
            }

            if (!_joyChecked[id])
            {
                _joyChecked[id] = true;
                _joyLayout[id] = LayoutFor(id);
            }
            if (_joyLayout[id] is not { } layout) continue;

            pad = Read(info, layout);
            return true;
        }
        return false;
    }

    /// <summary>Only things that look like a gamepad count; wheels, flight sticks and virtual devices are ignored.</summary>
    private static JoyLayout? LayoutFor(uint id)
    {
        try
        {
            if (joyGetDevCapsW((UIntPtr)id, out var caps, (uint)Marshal.SizeOf<JoyCaps>()) != 0) return null;
            var name = caps.Name ?? "";
            if (Has(name, "dualsense") || Has(name, "dualshock") || Has(name, "wireless controller") || Has(name, "ps4") || Has(name, "ps5"))
                return JoyLayout.PlayStation;
            if (Has(name, "pro controller") || Has(name, "switch") || Has(name, "joy-con"))
                return JoyLayout.Switch;
            if (Has(name, "gamepad") || Has(name, "controller") || Has(name, "xbox") || Has(name, "joypad"))
            {
                // Pads with 12 or more buttons count L2/R2 (LT/RT) as buttons 6 and 7 (Back and Start come after them); with 10 or 11 these are Back and Start.
                var layout = caps.NumButtons >= 12 ? JoyLayout.GenericTriggers : JoyLayout.Generic;
                XboxMode.Note($"Controle pelo joystick do Windows (winmm): \"{name}\", {caps.NumButtons} botões, layout {layout}.");
                return layout;
            }
            return null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or ArgumentException)
        {
            return null;
        }

        static bool Has(string text, string part) => text.Contains(part, StringComparison.OrdinalIgnoreCase);
    }

    private Pad Read(JoyInfoEx info, JoyLayout layout)
    {
        bool Down(int index) => index >= 0 && (info.Buttons & (1u << index)) != 0;

        // Button numbers, in the order: A (bottom), B (right), X (left), Y (top), LB, RB, LT, RT, Select, Start.
        int[] map = layout switch
        {
            JoyLayout.PlayStation => new[] { 1, 2, 0, 3, 4, 5, 6, 7, 8, 9 }, // Cross, Circle, Square, Triangle, L1, R1, L2, R2, Share, Options
            JoyLayout.Switch => new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 },       // B (bottom), A (right), Y (left), X (top), L, R, ZL, ZR, Minus, Plus
            JoyLayout.GenericTriggers => new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }, // A, B, X, Y, LB, RB, LT, RT, Back, Start
            _ => new[] { 0, 1, 2, 3, 4, 5, -1, -1, 6, 7 },                      // A, B, X, Y, LB, RB, Back, Start
        };

        var pad = new Pad
        {
            A = Down(map[0]),
            B = Down(map[1]),
            X = Down(map[2]),
            Y = Down(map[3]),
            LeftShoulder = Down(map[4]),
            RightShoulder = Down(map[5]),
            LeftTrigger = Down(map[6]),
            RightTrigger = Down(map[7]),
            Select = Down(map[8]),
            Start = Down(map[9]),
            R3 = Down(layout == JoyLayout.Generic ? 9 : 11),
            LX = (info.X - 32768f) / 32768f, LY = -(info.Y - 32768f) / 32768f,
            RX = (info.Z - 32768f) / 32768f, RY = -(info.R - 32768f) / 32768f,
        };

        // D-pad: the hat switch, in hundredths of a degree (0 = up); values above 36000 mean "centred".
        var hat = info.Pov;
        if (hat <= 36000)
        {
            pad.Up = hat >= 31500 || hat <= 4500;
            pad.Right = hat is >= 4500 and <= 13500;
            pad.Down = hat is >= 13500 and <= 22500;
            pad.Left = hat is >= 22500 and <= 31500;
        }

        // Left stick: 0..65535 with the middle at 32768. Y grows downwards here.
        const int centre = 32768;
        if (StickAsDpad)
        {
            pad.Left |= info.X < centre - StickDeadzone;
            pad.Right |= info.X > centre + StickDeadzone;
            pad.Up |= info.Y < centre - StickDeadzone;
            pad.Down |= info.Y > centre + StickDeadzone;
        }
        return pad;
    }

    // ---- Select + Start hold ---------------------------------------------------------------

    private void UpdateMenuCombo(bool both)
    {
        if (!both)
        {
            _menuComboStart = null;
            _menuComboFired = false;
            return;
        }

        var now = DateTime.UtcNow;
        _menuComboStart ??= now;
        if (_menuComboFired || now - _menuComboStart < MenuComboHold) return;

        _menuComboFired = true; // once per hold
        MenuComboHeld?.Invoke();
    }

    private void UpdateCombo(bool both)
    {
        if (!both)
        {
            _comboStart = null;
            _comboFired = false;
            return;
        }

        var now = DateTime.UtcNow;
        _comboStart ??= now;
        if (_comboFired || now - _comboStart < ComboHold) return;

        _comboFired = true; // once per hold
        ComboHeld?.Invoke();
    }

    private void Update(GamepadButton button, bool down, bool repeat)
    {
        if (!down) { _nextFire.Remove(button); return; }

        var now = DateTime.UtcNow;
        if (_nextFire.TryGetValue(button, out var due))
        {
            if (!repeat || now < due) return;
            _nextFire[button] = now + RepeatRate;
        }
        else
        {
            _nextFire[button] = now + RepeatDelay;
        }

        ButtonPressed?.Invoke(button);
    }

    // ---- Native ---------------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputGamepad
    {
        public ushort Buttons;
        public byte LeftTrigger;
        public byte RightTrigger;
        public short ThumbLX;
        public short ThumbLY;
        public short ThumbRX;
        public short ThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputState
    {
        public uint PacketNumber;
        public XInputGamepad Gamepad;
    }

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetState(uint userIndex, out XInputState state);

    [DllImport("xinput1_4.dll", EntryPoint = "#100")]
    private static extern uint XInputGetStateEx(uint userIndex, out XInputState state);

    [StructLayout(LayoutKind.Sequential)]
    private struct JoyInfoEx
    {
        public uint Size, Flags, X, Y, Z, R, U, V, Buttons, ButtonNumber, Pov, Reserved1, Reserved2;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct JoyCaps
    {
        public ushort Mid, Pid;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        public uint XMin, XMax, YMin, YMax, ZMin, ZMax, NumButtons, PeriodMin, PeriodMax, RMin, RMax, UMin, UMax, VMin, VMax, Caps, MaxAxes, NumAxes, MaxButtons;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string RegKey;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string OemVxD;
    }

    [DllImport("winmm.dll")]
    private static extern uint joyGetPosEx(uint joyId, ref JoyInfoEx info);

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern uint joyGetDevCapsW(UIntPtr joyId, out JoyCaps caps, uint size);
}
