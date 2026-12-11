using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace XenonLauncher.App;

/// <summary>
/// An arrow drawn over everything at the cursor's position while the controller is the mouse. Some screens (the Xbox full-screen experience, apps that
/// hide the pointer) show no cursor at all; this one is always visible, never takes the focus and lets every click through.
/// </summary>
internal sealed class PointerOverlay : Window
{
    private int _x = int.MinValue, _y = int.MinValue;
    private IntPtr _handle;

    public PointerOverlay()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Width = 26; Height = 34;
        IsHitTestVisible = false;
        Content = new Path
        {
            Data = Geometry.Parse("M 1,1 L 1,22 L 6.5,17.2 L 10.2,26 L 13.4,24.6 L 9.8,16 L 17,16 Z"),
            Fill = Brushes.White, Stroke = Brushes.Black, StrokeThickness = 1.4, StrokeLineJoin = PenLineJoin.Round,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 5, ShadowDepth = 1.5, Opacity = 0.55 },
        };
        Left = -200; Top = -200;
        SourceInitialized += (_, _) =>
        {
            _handle = new WindowInteropHelper(this).Handle;
            var style = GetWindowLongPtr(_handle, -20).ToInt64();
            SetWindowLongPtr(_handle, -20, new IntPtr(style | 0x08000000 | 0x00000080 | 0x00000020 /* NOACTIVATE, TOOLWINDOW, TRANSPARENT: clicks go through */));
        };
    }

    /// <summary>Puts the arrow's tip on the pixel (physical coordinates) and keeps it above every window.</summary>
    public void MoveTo(int x, int y)
    {
        if (_handle == IntPtr.Zero) return;
        if (x == _x && y == _y) return;
        _x = x; _y = y;
        SetWindowPos(_handle, new IntPtr(-1), x - 1, y - 1, 0, 0, 0x0001 | 0x0010 | 0x0040 /* no size, no activate, show */);
    }

    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
}
