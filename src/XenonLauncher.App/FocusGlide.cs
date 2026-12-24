using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace XenonLauncher.App;

/// <summary>
/// One focus ring for the whole screen: when the focus goes from one cover to another the ring glides over (and follows the tile while the row scrolls
/// and the tile zooms) instead of one tile lighting up and the other going out. It lives in a layer over the pages and never takes input.
/// With <see cref="Smooth"/> off it jumps at once.
/// </summary>
internal sealed class FocusGlide
{
    private readonly Canvas _layer;
    private readonly FrameworkElement _root;
    private readonly Border _ring = new() { IsHitTestVisible = false, Opacity = 0, Visibility = Visibility.Collapsed };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private Border? _frame;
    private Rect _now;
    private bool _hooked, _shown;
    private double _last;
    private double _until;

    public bool Smooth { get; set; } = true;

    public FocusGlide(Canvas layer, FrameworkElement root)
    {
        _layer = layer;
        _root = root;
        _layer.Children.Add(_ring);
    }

    /// <summary>The ring goes to this frame (the Border of a tile) and keeps following it for a moment.</summary>
    public void Follow(Border frame, Brush brush)
    {
        _frame = frame;
        _ring.BorderBrush = brush;
        _until = _clock.Elapsed.TotalSeconds + 0.8; // long enough for the row to finish scrolling and the tile to finish zooming
        if (!_shown && TryRect(out var rect))
        {
            _now = rect;
            Apply();
            _ring.Visibility = Visibility.Visible;
            _ring.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(Smooth ? 140 : 1)));
            _shown = true;
        }
        Hook();
    }

    public void Hide()
    {
        _frame = null;
        Unhook();
        if (!_shown) return;
        _shown = false;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(Smooth ? 110 : 1));
        fade.Completed += (_, _) => { if (!_shown) _ring.Visibility = Visibility.Collapsed; };
        _ring.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private bool TryRect(out Rect rect)
    {
        rect = default;
        if (_frame is not { IsVisible: true, IsLoaded: true, ActualWidth: > 0 }) return false;
        try { rect = _frame.TransformToAncestor(_root).TransformBounds(new Rect(0, 0, _frame.ActualWidth, _frame.ActualHeight)); return true; }
        catch (InvalidOperationException) { return false; }
    }

    private readonly MatrixTransform _move = new(Matrix.Identity);

    /// <summary>The ring keeps the size of the tile and is moved and scaled by a transform, so following it costs no layout pass.</summary>
    private void Apply()
    {
        if (_frame is null || _frame.ActualWidth <= 0) return;
        var w = _frame.ActualWidth;
        var h = _frame.ActualHeight;
        if (Math.Abs(_ring.Width - w) > 0.01 || double.IsNaN(_ring.Width)) { _ring.Width = w; _ring.Height = h; _ring.BorderThickness = _frame.BorderThickness; _ring.CornerRadius = _frame.CornerRadius; }
        _ring.RenderTransform = _move;
        _move.Matrix = new Matrix(_now.Width / w, 0, 0, _now.Height / h, _now.X, _now.Y);
    }

    private void Hook() { if (!_hooked) { _hooked = true; _last = _clock.Elapsed.TotalSeconds; CompositionTarget.Rendering += OnRender; } }

    private void Unhook() { if (_hooked) { _hooked = false; CompositionTarget.Rendering -= OnRender; } }

    private void OnRender(object? sender, EventArgs e)
    {
        if (_frame is null) { Unhook(); return; }
        if (!TryRect(out var target)) { Hide(); return; }
        var time = _clock.Elapsed.TotalSeconds;
        var dt = Math.Clamp(time - _last, 0.001, 0.05);
        _last = time;
        if (!Smooth) _now = target;
        else
        {
            var k = 1 - Math.Exp(-dt / 0.045); // ~45 ms time constant: quick, but visibly a glide
            _now = new Rect(_now.X + (target.X - _now.X) * k, _now.Y + (target.Y - _now.Y) * k,
                            _now.Width + (target.Width - _now.Width) * k, _now.Height + (target.Height - _now.Height) * k);
        }
        Apply();
        if (time > _until && Math.Abs(_now.X - target.X) < 0.3 && Math.Abs(_now.Y - target.Y) < 0.3 && Math.Abs(_now.Width - target.Width) < 0.3)
        {
            _now = target;
            Apply();
            Unhook();
        }
    }
}
