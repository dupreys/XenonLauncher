using System.Runtime.InteropServices;

namespace XenonLauncher.App;

/// <summary>A screen mode the main monitor supports.</summary>
internal readonly record struct DisplayMode(int Width, int Height, int Hz)
{
    public override string ToString() => $"{Width}×{Height} · {Hz} Hz";
}

/// <summary>Lists and changes the main monitor's resolution and refresh rate (Win32 EnumDisplaySettings / ChangeDisplaySettingsEx).</summary>
internal static class DisplayModes
{
    private const int EnumCurrent = -1;
    private const uint CdsUpdateRegistry = 0x1, CdsFullscreen = 0x4;
    private const uint FieldsWhd = 0x00080000 | 0x00100000 | 0x00400000; // width, height, frequency

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public ushort SpecVersion, DriverVersion, Size, DriverExtra;
        public uint Fields;
        public int PositionX, PositionY;
        public uint DisplayOrientation, DisplayFixedOutput;
        public short Color, Duplex, YResolution, TtOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public ushort LogPixels;
        public uint BitsPerPel, PelsWidth, PelsHeight, DisplayFlags, DisplayFrequency;
        public uint IcmMethod, IcmIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string? deviceName, int modeNum, ref DevMode mode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "ChangeDisplaySettingsExW")]
    private static extern int ChangeDisplaySettingsEx(string? deviceName, ref DevMode mode, IntPtr hwnd, uint flags, IntPtr param);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "ChangeDisplaySettingsExW")]
    private static extern int ChangeDisplaySettingsExReset(string? deviceName, IntPtr mode, IntPtr hwnd, uint flags, IntPtr param);

    private static DevMode Blank() => new() { DeviceName = "", FormName = "", Size = (ushort)Marshal.SizeOf<DevMode>() };

    public static DisplayMode? Current()
    {
        var dm = Blank();
        return EnumDisplaySettings(null, EnumCurrent, ref dm) ? new DisplayMode((int)dm.PelsWidth, (int)dm.PelsHeight, (int)dm.DisplayFrequency) : null;
    }

    /// <summary>Every 32-bit mode of at least 800x600 (refresh rates under 30 Hz are hardware defaults and left out), biggest first.</summary>
    public static List<DisplayMode> List()
    {
        var found = new HashSet<DisplayMode>();
        var dm = Blank();
        for (var i = 0; EnumDisplaySettings(null, i, ref dm); i++)
            if (dm.BitsPerPel == 32 && dm.PelsWidth >= 800 && dm.PelsHeight >= 600 && dm.DisplayFrequency >= 30)
                found.Add(new DisplayMode((int)dm.PelsWidth, (int)dm.PelsHeight, (int)dm.DisplayFrequency));
        return found.OrderByDescending(m => (long)m.Width * m.Height).ThenByDescending(m => m.Hz).ToList();
    }

    /// <summary>Tries the mode for now only (the registry keeps the old one); true when Windows accepted it.</summary>
    public static bool Try(DisplayMode mode)
    {
        var dm = Blank();
        dm.PelsWidth = (uint)mode.Width; dm.PelsHeight = (uint)mode.Height; dm.DisplayFrequency = (uint)mode.Hz; dm.BitsPerPel = 32;
        dm.Fields = FieldsWhd | 0x00040000; // + bits per pel
        return ChangeDisplaySettingsEx(null, ref dm, IntPtr.Zero, CdsFullscreen, IntPtr.Zero) == 0;
    }

    /// <summary>Makes the mode that is on screen the permanent one.</summary>
    public static bool Keep(DisplayMode mode)
    {
        var dm = Blank();
        dm.PelsWidth = (uint)mode.Width; dm.PelsHeight = (uint)mode.Height; dm.DisplayFrequency = (uint)mode.Hz; dm.BitsPerPel = 32;
        dm.Fields = FieldsWhd | 0x00040000;
        return ChangeDisplaySettingsEx(null, ref dm, IntPtr.Zero, CdsUpdateRegistry, IntPtr.Zero) == 0;
    }

    /// <summary>Goes back to the mode saved in the registry (the one from before Try).</summary>
    public static void Revert() => ChangeDisplaySettingsExReset(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
}
