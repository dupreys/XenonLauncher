using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Media;

namespace XenonLauncher.App;

/// <summary>
/// Scrolls a ScrollViewer to a place with a short ease-out instead of jumping (the rows of the Home and the library grid). Every frame moves it
/// from where it is now, so pressing the stick again while it moves just changes where it is heading, without a jerk.
/// </summary>
internal static class SmoothScroll
{
    private sealed class Move { public double From, To; public long Start; public double Ms; public bool Vertical; }

    private static readonly Dictionary<ScrollViewer, Move> Active = new();
    private static bool _hooked;

    public static void Horizontal(ScrollViewer scroll, double target, int ms = 300) => Go(scroll, target, ms, false);

    public static void Vertical(ScrollViewer scroll, double target, int ms = 260) => Go(scroll, target, ms, true);

    private static void Go(ScrollViewer scroll, double target, int ms, bool vertical)
    {
        var max = vertical ? scroll.ScrollableHeight : scroll.ScrollableWidth;
        target = Math.Clamp(target, 0, Math.Max(0, max));
        var now = vertical ? scroll.VerticalOffset : scroll.HorizontalOffset;
        if (Math.Abs(target - now) < 1.5)
        {
            Active.Remove(scroll);
            if (vertical) scroll.ScrollToVerticalOffset(target); else scroll.ScrollToHorizontalOffset(target);
            return;
        }
        // a long way (a jump to the other end of a list) is quicker than a slow trip
        Active[scroll] = new Move { From = now, To = target, Start = Stopwatch.GetTimestamp(), Ms = Math.Clamp(ms * (0.6 + Math.Min(1, Math.Abs(target - now) / 1200.0) * 0.5), 140, ms), Vertical = vertical };
        if (_hooked) return;
        _hooked = true;
        CompositionTarget.Rendering += OnFrame;
    }

    private static void OnFrame(object? sender, EventArgs e)
    {
        if (Active.Count == 0) { CompositionTarget.Rendering -= OnFrame; _hooked = false; return; }
        var done = new List<ScrollViewer>();
        foreach (var (scroll, move) in Active.ToList())
        {
            var t = (Stopwatch.GetTimestamp() - move.Start) * 1000.0 / Stopwatch.Frequency / move.Ms;
            var finished = t >= 1;
            var eased = finished ? 1 : 1 - Math.Pow(1 - t, 4); // ease out, quartic
            var value = move.From + (move.To - move.From) * eased;
            if (move.Vertical) scroll.ScrollToVerticalOffset(value); else scroll.ScrollToHorizontalOffset(value);
            if (finished) done.Add(scroll);
        }
        foreach (var scroll in done) Active.Remove(scroll);
    }
}
