using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using XenonLauncher.Core;

namespace XenonLauncher.App;

/// <summary>The captures taken with the Windows Game Bar (Win+Alt+PrtScn, Win+Alt+R): the folder, the list and the delete.</summary>
public static class MediaFiles
{
    private static readonly string[] Pictures = { ".png", ".jpg", ".jpeg", ".bmp" };
    private static readonly string[] Videos = { ".mp4", ".mkv", ".webm", ".mov", ".avi" };

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Captures");

    public static bool IsVideo(string path) => Videos.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>The captures, newest first.</summary>
    public static List<string> List()
    {
        try
        {
            if (!Directory.Exists(Folder)) return new List<string>();
            return Directory.EnumerateFiles(Folder)
                .Where(f => Pictures.Concat(Videos).Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                .OrderByDescending(f => File.GetLastWriteTime(f))
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new List<string>(); }
    }

    /// <summary>Deletes the file for good (it does not go to the Recycle Bin).</summary>
    public static bool Delete(string path)
    {
        try
        {
            File.Delete(path);
            return !File.Exists(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}

/// <summary>The "Mídias" screen, the same in both modes: a grid of the captures (thumbnails made by Windows). A capture opens in a full-window viewer (picture or video,
/// with pause, seek bar, previous/next and delete to the Recycle Bin). The controller goes through <see cref="HandlePad"/>; the keyboard and the mouse through the controls.</summary>
public sealed class MediaView : Grid
{
    private readonly double _scale;
    private readonly Brush _card, _soft, _text, _accent;
    private readonly WrapPanel _grid = new();
    private readonly TextBlock _empty = new();
    private List<string> _files = new();
    private int _index = -1;
    private string? _lastOpened, _pending;
    private Grid? _dlg;      // the delete question over the grid (a capture that is not open)
    private Panel? _dlgHost;

    // viewer (added over the whole window while a capture is open)
    private Panel? _host;
    private Grid? _overlay;
    private Grid? _stage;
    private MediaElement? _video;
    private Border? _bar, _top, _confirm;
    private TextBlock? _caption, _time, _playGlyph;
    private Slider? _seek;
    private System.Windows.Threading.DispatcherTimer? _tick, _hide;
    private bool _playing = true, _updating, _deleteArmed, _dragging;

    public Action<string>? Say { get; set; }
    public Action? StateChanged { get; set; }

    /// <summary>"grid", "view" or "ask": what the hints at the bottom of the screen must show.</summary>
    public string Mode => _dlg is not null || (_overlay is not null && _deleteArmed) ? "ask" : _overlay is not null ? (_video is not null ? "video" : "view") : "grid";

    public MediaView(Brush card, Brush soft, Brush accent, double scale, Brush? text = null)
    {
        _card = card; _soft = soft; _accent = accent; _scale = scale; _text = text ?? Brushes.White;
        double F(double v) => Math.Round(v * scale);
        Margin = new Thickness(F(6)); // room for the focus ring of the first tiles (it was cut at the edge)
        _empty.FontSize = F(14); _empty.TextWrapping = TextWrapping.Wrap; _empty.Foreground = soft; _empty.Margin = new Thickness(0, F(8), 0, 0); _empty.Visibility = Visibility.Collapsed;
        var box = new StackPanel();
        var tip = new TextBlock { Text = AppTexts.T("X / Delete: excluir a captura selecionada"), FontSize = F(12), Foreground = soft, Margin = new Thickness(0, 0, 0, F(10)) };
        box.Children.Add(tip);
        box.Children.Add(_empty);
        box.Children.Add(_grid);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Delete && !IsBusy && Keyboard.FocusedElement is Button { Tag: string p }) { AskDeleteTile(p); e.Handled = true; }
        };
        Children.Add(box);
        Unloaded += (_, _) => { CloseDialog(); CloseViewer(focus: false); };
        Reload();
    }

    private static ControlTemplate Plain(string extra = "") => (ControlTemplate)XamlReader.Parse(
        "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'><Border x:Name='B' CornerRadius='10' Background='{TemplateBinding Background}' BorderThickness='2' BorderBrush='Transparent'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border><ControlTemplate.Triggers><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='B' Property='BorderBrush' Value='#FFFFFFFF'/></Trigger><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='B' Property='BorderBrush' Value='#66FFFFFF'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");

    private Button BarButton(string glyph, Action click, out TextBlock label)
    {
        label = new TextBlock { Text = glyph, FontSize = Math.Round(22 * _scale), Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontFamily = new FontFamily("Segoe UI Symbol, Segoe UI Emoji") };
        var button = new Button
        {
            Content = label, Width = Math.Round(60 * _scale), Height = Math.Round(48 * _scale), Margin = new Thickness(5, 0, 5, 0), Background = new SolidColorBrush(Color.FromArgb(0x55, 255, 255, 255)),
            BorderThickness = new Thickness(0), Cursor = Cursors.Hand, Template = Plain(), FocusVisualStyle = null, Focusable = false,
        };
        button.Click += (_, _) => { click(); Wake(); };
        return button;
    }

    private Button Tile(string path)
    {
        double F(double v) => Math.Round(v * _scale);
        var image = new Image { Stretch = Stretch.UniformToFill };
        var holder = new Grid { Background = new SolidColorBrush(Color.FromRgb(0x14, 0x19, 0x24)) };
        holder.Children.Add(image);
        if (MediaFiles.IsVideo(path))
            holder.Children.Add(new Border
            {
                Width = F(44), Height = F(44), CornerRadius = new CornerRadius(F(22)), Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = "▶", FontSize = F(18), Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(F(3), 0, 0, 0) },
            });
        holder.Children.Add(new TextBlock
        {
            Text = File.GetLastWriteTime(path).ToString("g", System.Globalization.CultureInfo.CurrentUICulture), FontSize = F(11), Foreground = Brushes.White, Margin = new Thickness(F(8), 0, 0, F(6)),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 6, ShadowDepth = 1, Opacity = 0.9 },
        });
        var inner = F(260) - 8;
        holder.Width = inner; holder.Height = F(146) - 8; holder.Margin = new Thickness(4);
        holder.Clip = new RectangleGeometry(new Rect(0, 0, inner, F(146) - 8), F(9), F(9));
        // the ring is a separate frame drawn over the picture (inside the tile), so nothing can cut it
        var ring = new Border { CornerRadius = new CornerRadius(F(12)), BorderThickness = new Thickness(3), BorderBrush = Brushes.Transparent, IsHitTestVisible = false };
        var box = new Grid { Width = F(260), Height = F(146), Children = { holder, ring } };
        var button = new Button
        {
            Content = box, Tag = path, Margin = new Thickness(0, 0, F(12), F(12)), Padding = new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Cursor = Cursors.Hand, FocusVisualStyle = null,
            Template = (ControlTemplate)XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'><ContentPresenter/></ControlTemplate>"),
        };
        button.GotKeyboardFocus += (_, _) => { ring.BorderBrush = _accent; button.BringIntoView(); };
        button.LostKeyboardFocus += (_, _) => ring.BorderBrush = Brushes.Transparent;
        button.MouseEnter += (_, _) => { if (!button.IsKeyboardFocused) ring.BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 255, 255, 255)); };
        button.MouseLeave += (_, _) => { if (!button.IsKeyboardFocused) ring.BorderBrush = Brushes.Transparent; };
        button.Click += (_, _) => Open(path);
        var menu = new ContextMenu();
        var del = new MenuItem { Header = AppTexts.T("Excluir") };
        del.Click += (_, _) => AskDeleteTile(path);
        menu.Items.Add(del);
        button.ContextMenu = menu;
        _ = LoadThumbAsync(path, image, (int)F(260) * 2, (int)F(146) * 2);
        return button;
    }

    private static async Task LoadThumbAsync(string path, Image image, int width, int height)
    {
        var source = await Task.Run(() => ShellThumbnail.Get(path, width, height));
        if (source is not null) image.Source = source;
    }

    public void Reload()
    {
        _grid.Children.Clear();
        _files = MediaFiles.List();
        _empty.Visibility = _files.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _empty.Text = AppTexts.T("Nenhuma captura encontrada em") + " " + MediaFiles.Folder + ". " + AppTexts.T("Use o Game Bar do Windows (Win+Alt+PrtScn para foto, Win+Alt+R para vídeo).");
        foreach (var file in _files) _grid.Children.Add(Tile(file));
    }

    public void FocusFirst()
    {
        if (IsViewing) { _overlay!.Focus(); return; }
        var target = _lastOpened is not null ? _grid.Children.OfType<Button>().FirstOrDefault(b => (string)b.Tag == _lastOpened) : null;
        (target ?? _grid.Children.OfType<Button>().FirstOrDefault())?.Focus();
    }

    public bool IsViewing => _overlay is not null;
    private bool IsBusy => _overlay is not null || _dlg is not null;

    // ---- viewer ------------------------------------------------------------------------------------------------------

    private void Open(string path)
    {
        _index = _files.IndexOf(path);
        if (_index < 0 || Window.GetWindow(this)?.Content is not Panel host) return;
        _host = host;
        double F(double v) => Math.Round(v * _scale);

        _overlay = new Grid { Background = Brushes.Black, Focusable = true, FocusVisualStyle = null, Cursor = Cursors.Arrow };
        Panel.SetZIndex(_overlay, 9000);
        Grid.SetRowSpan(_overlay, 100);
        Grid.SetColumnSpan(_overlay, 100);
        _stage = new Grid();
        _overlay.Children.Add(_stage);

        // top: name of the capture
        _caption = new TextBlock { FontSize = F(16), Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis };
        _top = new Border
        {
            VerticalAlignment = VerticalAlignment.Top, Padding = new Thickness(F(28), F(16), F(28), F(30)), Child = _caption, IsHitTestVisible = false,
            Background = new LinearGradientBrush(Color.FromArgb(0xCC, 0, 0, 0), Colors.Transparent, 90),
        };
        _overlay.Children.Add(_top);

        // bottom: seek bar and buttons
        _seek = new Slider { Minimum = 0, Maximum = 1, IsMoveToPointEnabled = true, Focusable = false, Margin = new Thickness(0, 0, 0, F(10)), Foreground = _accent };
        _seek.PreviewMouseLeftButtonDown += (_, _) => _dragging = true;
        _seek.PreviewMouseLeftButtonUp += (_, _) => { _dragging = false; if (_video is not null) _video.Position = TimeSpan.FromSeconds(_seek.Value); };
        _seek.ValueChanged += (_, _) => { if (!_updating && _video is not null && !_dragging) _video.Position = TimeSpan.FromSeconds(_seek.Value); };
        _time = new TextBlock { FontSize = F(14), Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(F(14), 0, 0, 0) };
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(BarButton("⏮", () => Step(-1), out _));
        row.Children.Add(BarButton("⏪", () => Seek(-10), out _));
        row.Children.Add(BarButton("⏸", TogglePlay, out _playGlyph));
        row.Children.Add(BarButton("⏩", () => Seek(10), out _));
        row.Children.Add(BarButton("⏭", () => Step(+1), out _));
        row.Children.Add(BarButton("🗑", AskDelete, out _));
        row.Children.Add(BarButton("✕", () => CloseViewer(), out _));
        row.Children.Add(_time);
        var bottom = new StackPanel();
        bottom.Children.Add(_seek);
        bottom.Children.Add(row);
        _bar = new Border
        {
            VerticalAlignment = VerticalAlignment.Bottom, Padding = new Thickness(F(40), F(36), F(40), F(22)), Child = bottom,
            Background = new LinearGradientBrush(Colors.Transparent, Color.FromArgb(0xDD, 0, 0, 0), 90),
        };
        _overlay.Children.Add(_bar);

        // delete confirmation
        _confirm = new Border
        {
            Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(F(16)), Padding = new Thickness(F(30), F(22), F(30), F(22)),
            Background = new SolidColorBrush(Color.FromArgb(0xEE, 0x14, 0x19, 0x24)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x44, 255, 255, 255)), BorderThickness = new Thickness(1),
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = AppTexts.T("Excluir esta captura?"), FontSize = F(22), FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = AppTexts.T("Ela será apagada de vez, sem ir para a Lixeira."), FontSize = F(14), Foreground = _soft, Margin = new Thickness(0, F(6), 0, F(14)), HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = AppTexts.T("A / Enter excluir  ·  B / Esc cancelar"), FontSize = F(14), Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center },
                },
            },
        };
        _overlay.Children.Add(_confirm);

        _overlay.PreviewKeyDown += OnKey;
        _overlay.MouseMove += (_, _) => Wake();
        _host.Children.Add(_overlay);

        _tick = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _tick.Tick += (_, _) => Progress();
        _tick.Start();
        _hide = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _hide.Tick += (_, _) => { _hide.Stop(); if (!_deleteArmed && _playing && _video is not null) SetBars(false); };

        Show();
        _overlay.Focus();
        Keyboard.Focus(_overlay);
        StateChanged?.Invoke();
    }

    private void SetBars(bool visible)
    {
        if (_bar is null || _top is null) return;
        _bar.Visibility = _top.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (_overlay is not null) _overlay.Cursor = visible ? Cursors.Arrow : Cursors.None;
    }

    private void Wake()
    {
        SetBars(true);
        _hide?.Stop();
        _hide?.Start();
    }

    private void Show()
    {
        if (_stage is null || _caption is null) return;
        SetDeleteArmed(false);
        StopVideo();
        _playing = true;
        _stage.Children.Clear();
        var path = _files[_index];
        _lastOpened = path;
        _caption.Text = $"{_index + 1}/{_files.Count}  ·  {Path.GetFileName(path)}";
        var video = MediaFiles.IsVideo(path);
        _seek!.Visibility = _time!.Visibility = video ? Visibility.Visible : Visibility.Collapsed;
        _playGlyph!.Text = "⏸";
        try
        {
            if (video)
            {
                _video = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, Stretch = Stretch.Uniform, Volume = 0.8, Source = new Uri(path) };
                _video.MediaOpened += (_, _) =>
                {
                    if (_video is null || !_video.NaturalDuration.HasTimeSpan) return;
                    _seek.Maximum = Math.Max(1, _video.NaturalDuration.TimeSpan.TotalSeconds);
                };
                _video.MediaEnded += (_, _) => { if (_video is null) return; _video.Position = TimeSpan.Zero; _video.Pause(); _playing = false; _playGlyph!.Text = "▶"; Wake(); };
                _video.MediaFailed += (_, _) => Say?.Invoke(AppTexts.T("Não consegui reproduzir este vídeo."));
                _stage.Children.Add(_video);
                _video.Play();
            }
            else
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 2560;
                bitmap.UriSource = new Uri(path);
                bitmap.EndInit();
                bitmap.Freeze();
                _stage.Children.Add(new Image { Source = bitmap, Stretch = Stretch.Uniform });
            }
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidOperationException or UriFormatException or FileFormatException)
        {
            Say?.Invoke(AppTexts.T("Não consegui abrir esta captura."));
        }
        StateChanged?.Invoke();
        Wake();
    }

    private void Progress()
    {
        if (_video is null || _seek is null || _time is null || _dragging) return;
        var total = _video.NaturalDuration.HasTimeSpan ? _video.NaturalDuration.TimeSpan : TimeSpan.Zero;
        _updating = true;
        _seek.Value = Math.Min(_seek.Maximum, _video.Position.TotalSeconds);
        _updating = false;
        string Fmt(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
        _time.Text = Fmt(_video.Position) + " / " + Fmt(total);
    }

    private void StopVideo()
    {
        if (_video is null) return;
        try { _video.Stop(); _video.Close(); } catch (InvalidOperationException) { }
        _video = null;
    }

    private void Step(int delta)
    {
        if (_files.Count == 0) return;
        _index = (_index + delta + _files.Count) % _files.Count;
        Show();
    }

    private void Seek(int seconds)
    {
        if (_video is null) return;
        var total = _video.NaturalDuration.HasTimeSpan ? _video.NaturalDuration.TimeSpan : TimeSpan.MaxValue;
        var target = _video.Position + TimeSpan.FromSeconds(seconds);
        if (target < TimeSpan.Zero) target = TimeSpan.Zero;
        if (target > total) target = total;
        _video.Position = target;
        Progress();
        Wake();
    }

    private void TogglePlay()
    {
        if (_video is null) return;
        if (_playing) { _video.Pause(); _playing = false; _playGlyph!.Text = "▶"; }
        else { _video.Play(); _playing = true; _playGlyph!.Text = "⏸"; }
        Wake();
    }

    private void SetDeleteArmed(bool value)
    {
        _deleteArmed = value;
        if (_confirm is not null) _confirm.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        StateChanged?.Invoke();
    }

    private void AskDelete()
    {
        if (_index < 0 || _index >= _files.Count) return;
        _pending = _files[_index];
        SetDeleteArmed(true);
        SetBars(true);
        _hide?.Stop();
    }

    /// <summary>Asks to delete a capture from the grid, without opening it.</summary>
    private void AskDeleteTile(string path)
    {
        if (IsBusy || Window.GetWindow(this)?.Content is not Panel host) return;
        double F(double v) => Math.Round(v * _scale);
        _pending = path;
        _deleteArmed = true;
        _dlgHost = host;
        _dlg = new Grid { Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), Focusable = true, FocusVisualStyle = null };
        Panel.SetZIndex(_dlg, 9500);
        Grid.SetRowSpan(_dlg, 100);
        Grid.SetColumnSpan(_dlg, 100);
        var box = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(F(16)), Padding = new Thickness(F(30), F(22), F(30), F(22)),
            Background = new SolidColorBrush(Color.FromRgb(0x14, 0x19, 0x24)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x44, 255, 255, 255)), BorderThickness = new Thickness(1),
        };
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = AppTexts.T("Excluir esta captura?"), FontSize = F(22), FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center });
        stack.Children.Add(new TextBlock { Text = Path.GetFileName(path), FontSize = F(13), Foreground = _soft, Margin = new Thickness(0, F(6), 0, 0), HorizontalAlignment = HorizontalAlignment.Center });
        stack.Children.Add(new TextBlock { Text = AppTexts.T("Ela será apagada de vez, sem ir para a Lixeira."), FontSize = F(14), Foreground = _soft, Margin = new Thickness(0, F(6), 0, F(14)), HorizontalAlignment = HorizontalAlignment.Center });
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        Button Choice(string text, Action act)
        {
            var b = new Button { Content = new TextBlock { Text = text, FontSize = F(16), Foreground = Brushes.White, Margin = new Thickness(F(18), F(8), F(18), F(8)) }, Margin = new Thickness(6, 0, 6, 0), Background = new SolidColorBrush(Color.FromArgb(0x55, 255, 255, 255)), BorderThickness = new Thickness(0), Template = Plain(), FocusVisualStyle = null, Cursor = Cursors.Hand, Focusable = false };
            b.Click += (_, _) => act();
            return b;
        }
        row.Children.Add(Choice(AppTexts.T("Excluir") + " (A)", ConfirmDelete));
        row.Children.Add(Choice(AppTexts.T("Cancelar") + " (B)", () => Back()));
        stack.Children.Add(row);
        box.Child = stack;
        _dlg.Children.Add(box);
        _dlg.PreviewKeyDown += OnKey;
        host.Children.Add(_dlg);
        _dlg.Focus();
        Keyboard.Focus(_dlg);
        StateChanged?.Invoke();
    }

    private void CloseDialog()
    {
        if (_dlg is null) return;
        _dlgHost?.Children.Remove(_dlg);
        _dlg = null; _dlgHost = null; _deleteArmed = false;
        StateChanged?.Invoke();
    }

    private void ConfirmDelete()
    {
        if (_dlg is not null)
        {
            var gone = _pending;
            CloseDialog();
            if (gone is null) return;
            if (!MediaFiles.Delete(gone)) { Say?.Invoke(AppTexts.T("Não consegui excluir esta captura.")); FocusFirst(); return; }
            Say?.Invoke(AppTexts.T("Captura excluída."));
            var at = _grid.Children.OfType<Button>().ToList().FindIndex(b => (string)b.Tag == gone);
            _files.Remove(gone);
            if (at >= 0) _grid.Children.RemoveAt(at);
            _empty.Visibility = _files.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            _lastOpened = _grid.Children.OfType<Button>().Skip(Math.Max(0, at - (at >= _grid.Children.Count ? 1 : 0))).FirstOrDefault()?.Tag as string;
            Dispatcher.BeginInvoke(new Action(FocusFirst), System.Windows.Threading.DispatcherPriority.Loaded);
            return;
        }
        var path = _files[_index];
        StopVideo();
        _stage?.Children.Clear();
        SetDeleteArmed(false);
        if (!MediaFiles.Delete(path)) { Say?.Invoke(AppTexts.T("Não consegui excluir esta captura.")); Show(); return; }
        Say?.Invoke(AppTexts.T("Captura excluída."));
        _files.RemoveAt(_index);
        var tile = _grid.Children.OfType<Button>().FirstOrDefault(b => (string)b.Tag == path);
        if (tile is not null) _grid.Children.Remove(tile);
        if (_files.Count == 0) { CloseViewer(); Reload(); return; }
        if (_index >= _files.Count) _index = _files.Count - 1;
        Show();
    }

    public void CloseViewer(bool focus = true)
    {
        _tick?.Stop(); _hide?.Stop();
        _tick = _hide = null;
        StopVideo();
        if (_overlay is not null && _host is not null) _host.Children.Remove(_overlay);
        _overlay = null; _stage = null; _host = null;
        _empty.Visibility = _files.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (focus) Dispatcher.BeginInvoke(new Action(FocusFirst), System.Windows.Threading.DispatcherPriority.Loaded);
        StateChanged?.Invoke();
    }

    /// <summary>Back (B / Esc): cancels the delete question, then closes the viewer. False when there was nothing to close (the screen itself closes then).</summary>
    public bool Back()
    {
        if (_dlg is not null) { CloseDialog(); Dispatcher.BeginInvoke(new Action(FocusFirst), System.Windows.Threading.DispatcherPriority.Loaded); return true; }
        if (!IsViewing) return false;
        if (_deleteArmed) { SetDeleteArmed(false); Wake(); return true; }
        CloseViewer();
        return true;
    }

    private bool IsVideoOpen => _video is not null;

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (!IsBusy) return;
        if (_deleteArmed)
        {
            if (e.Key is Key.Enter or Key.Delete) ConfirmDelete();
            else if (e.Key is Key.Escape or Key.Back) Back();
            e.Handled = true;
            return;
        }
        switch (e.Key)
        {
            case Key.Left: if (IsVideoOpen) Seek(-10); else Step(-1); break;
            case Key.Right: if (IsVideoOpen) Seek(10); else Step(+1); break;
            case Key.Up or Key.PageUp: Step(-1); break;
            case Key.Down or Key.PageDown: Step(+1); break;
            case Key.Enter or Key.Space: if (IsVideoOpen) TogglePlay(); else Wake(); break;
            case Key.Delete: AskDelete(); break;
            case Key.Escape or Key.Back: Back(); break;
            default: Wake(); return;
        }
        e.Handled = true;
    }

    /// <summary>The controller while the viewer is open (true = handled).</summary>
    public bool HandlePad(GamepadButton button)
    {
        if (!IsBusy)
        {
            if (button is GamepadButton.X or GamepadButton.Y && Keyboard.FocusedElement is Button { Tag: string p } && _grid.Children.Contains((UIElement)Keyboard.FocusedElement)) { AskDeleteTile(p); return true; }
            return false;
        }
        if (_deleteArmed)
        {
            if (button == GamepadButton.A) ConfirmDelete();
            else if (button == GamepadButton.B) Back();
            return true;
        }
        switch (button)
        {
            case GamepadButton.Left: if (IsVideoOpen) Seek(-10); else Step(-1); break;
            case GamepadButton.Right: if (IsVideoOpen) Seek(10); else Step(+1); break;
            case GamepadButton.Up or GamepadButton.LeftShoulder: Step(-1); break;
            case GamepadButton.Down or GamepadButton.RightShoulder: Step(+1); break;
            case GamepadButton.A: if (IsVideoOpen) TogglePlay(); else Wake(); break;
            case GamepadButton.X or GamepadButton.Y: AskDelete(); break;
            case GamepadButton.B: Back(); break;
        }
        return true; // nothing else moves while a capture is on screen
    }
}
