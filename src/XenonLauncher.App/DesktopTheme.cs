using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace XenonLauncher.App;

/// <summary>Look of the desktop mode: follows the Windows 11 theme (light or dark), the accent colour and the Mica backdrop, like File Explorer.</summary>
internal static class DesktopTheme
{
    /// <summary>Raised when the theme was changed in the settings; the open desktop windows then restyle themselves.</summary>
    public static event Action? Changed;

    public static void RaiseChanged() => Changed?.Invoke();

    /// <summary>Light or dark: the user's choice, or the Windows theme when it is on Automatic.</summary>
    public static bool IsLight() => App.Settings.DesktopTheme switch
    {
        "Light" => true,
        "Dark" => false,
        _ => SystemIsLight(),
    };

    private static bool SystemIsLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value != 0;
        }
        catch (Exception) { return false; }
    }

    /// <summary>Mica needs Windows 11 22H2 (build 22621) or newer.</summary>
    public static bool MicaAvailable => Environment.OSVersion.Version.Build >= 22621;

    private static SolidColorBrush Brush(string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }

    public static void Apply(ResourceDictionary r, bool light, bool mica)
    {
        var glass = SystemParameters.WindowGlassColor;
        var accent = Color.FromRgb(glass.R, glass.G, glass.B);
        var accentBrush = new SolidColorBrush(accent);
        accentBrush.Freeze();

        r["DBack"] = mica ? Brushes.Transparent : Brush(light ? "#FFF3F3F3" : "#FF202020");
        r["DCard"] = Brush(light ? "#B3FFFFFF" : "#B32B2B2B");
        r["DText"] = Brush(light ? "#E4000000" : "#FFFFFFFF");
        r["DTextSoft"] = Brush(light ? "#9E000000" : "#C5FFFFFF");
        r["DHover"] = Brush(light ? "#0A000000" : "#0FFFFFFF");
        r["DSelected"] = Brush(light ? "#12000000" : "#1AFFFFFF");
        r["DStroke"] = Brush(light ? "#14000000" : "#19FFFFFF");
        r["DAccent"] = accentBrush;
        // white text on the accent unless the accent is very light
        var luminance = (0.299 * accent.R + 0.587 * accent.G + 0.114 * accent.B) / 255.0;
        r["DOnAccent"] = luminance > 0.62 ? Brushes.Black : Brushes.White;
    }

    /// <summary>Applies the dark title bar and the Mica backdrop to the window (Windows 11 only). True when Mica is on.</summary>
    public static bool ApplyBackdrop(Window window, bool light)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return false;
        try
        {
            var dark = light ? 0 : 1;
            DwmSetWindowAttribute(handle, 20 /* immersive dark mode */, ref dark, sizeof(int));
            if (!MicaAvailable) return false;
            var mica = 2; // Mica
            DwmSetWindowAttribute(handle, 38 /* system backdrop type */, ref mica, sizeof(int));
            var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            DwmExtendFrameIntoClientArea(handle, ref margins);
            if (HwndSource.FromHwnd(handle)?.CompositionTarget is { } target) target.BackgroundColor = Colors.Transparent;
            return true;
        }
        catch (Exception) { return false; }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Margins { public int Left, Right, Top, Bottom; }
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(IntPtr window, ref Margins margins);
}
