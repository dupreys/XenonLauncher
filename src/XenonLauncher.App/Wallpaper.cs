using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace XenonLauncher.App;

/// <summary>
/// Sizes a full-screen wallpaper. Ultra-wide art (3840x1240) used to be zoomed to cover a 16:9 screen, almost doubling it and losing sharpness.
/// Now it is enlarged only a little past the screen's width and its lower edge fades into the dark background; other art still fills the screen.
/// </summary>
public static class Wallpaper
{
    private const double MaxZoom = 1.12;   // how far past "fit the width" a wide picture may grow
    private const double WideAspect = 2.0;

    public static void Attach(Image image, FrameworkElement host, UIElement fade)
    {
        void Update() => Fit(image, host, fade);
        // The page is hidden when the picture is set, so its size may still be 0 (first visit): fit again once it is shown and laid out.
        DependencyPropertyDescriptor.FromProperty(Image.SourceProperty, typeof(Image))?.AddValueChanged(image, (_, _) =>
        {
            Update();
            image.Dispatcher.BeginInvoke(new Action(Update), System.Windows.Threading.DispatcherPriority.Loaded);
        });
        host.SizeChanged += (_, _) => Update();
        host.IsVisibleChanged += (_, _) =>
        {
            Update();
            image.Dispatcher.BeginInvoke(new Action(Update), System.Windows.Threading.DispatcherPriority.Loaded);
        };
        image.Loaded += (_, _) => Update();
        Update();
    }

    private static void Fit(Image image, FrameworkElement host, UIElement fade)
    {
        double hostW = host.ActualWidth, hostH = host.ActualHeight;
        if ((hostW <= 0 || hostH <= 0) && Window.GetWindow(host) is { } window) { hostW = window.ActualWidth; hostH = window.ActualHeight; }
        var source = image.Source;
        if (source is null || hostW <= 0 || hostH <= 0 || source.Height <= 0) { Reset(image, fade); return; }

        var aspect = source.Width / source.Height;
        if (aspect < WideAspect) { Reset(image, fade); return; }

        var width = Math.Max(hostW, Math.Min(Math.Max(hostW, hostH * aspect), hostW * MaxZoom));
        var height = width / aspect;
        if (height >= hostH) { Reset(image, fade); return; }   // already tall enough: plain fill

        image.Stretch = Stretch.Fill;
        image.Width = width;
        image.Height = height;
        image.HorizontalAlignment = HorizontalAlignment.Right;
        image.VerticalAlignment = VerticalAlignment.Top;
        fade.Visibility = Visibility.Visible;
    }

    private static void Reset(Image image, UIElement fade)
    {
        image.Stretch = Stretch.UniformToFill;
        image.ClearValue(FrameworkElement.WidthProperty);
        image.ClearValue(FrameworkElement.HeightProperty);
        image.HorizontalAlignment = HorizontalAlignment.Right;
        image.VerticalAlignment = VerticalAlignment.Stretch;
        fade.Visibility = Visibility.Collapsed;
    }
}
