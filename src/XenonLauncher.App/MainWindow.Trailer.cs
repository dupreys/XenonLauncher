using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using XenonLauncher.Core;

namespace XenonLauncher.App;

// The trailer of the game page (Steam, Xbox), next to the first screenshot: a tile with the poster that opens a full-screen player with sound.
// Steam and the Xbox store give HLS streams (Steam's mp4 links are gone), which WPF's MediaElement cannot play, so the player is the Edge WebView2
// (already used by the sign-in windows) running hls.js, bundled in Assets/hls.min.js, as Scarlett's player does with its own media component.
// A pausa, esquerda/direita avançam e B fecha.
public partial class MainWindow
{
    private bool TrailerOpen => TrailerOverlay.Visibility == Visibility.Visible;
    private WebView2? _trailerWeb;
    private Task<bool>? _trailerReady;
    private System.Windows.Threading.DispatcherTimer? _trailerIdle;
    private Button? _trailerTile; // the tile that opened the player: the selector goes back to it

    private Button MakeTrailerTile(GameTrailer trailer)
    {
        var grid = new Grid { Background = new SolidColorBrush(Color.FromRgb(0x14, 0x19, 0x24)) };
        if (trailer.ThumbUrl.Length > 0) grid.Children.Add(new Image { Source = RemoteImage(trailer.ThumbUrl, 640), Stretch = Stretch.UniformToFill });
        grid.Children.Add(new Border
        {
            Width = 64, Height = 64, CornerRadius = new CornerRadius(32), Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
            Child = new TextBlock { Text = "▶", FontSize = 26, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) },
        });
        grid.Children.Add(new TextBlock
        {
            Text = AppTexts.T("Trailer"), FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(16, 0, 0, 12),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, ShadowDepth = 1, Opacity = 0.9 },
        });
        var button = new Button { Style = (Style)FindResource("ShotTile"), Content = grid };
        button.GotKeyboardFocus += (_, _) => KeepInView(button);
        button.Click += (_, _) => { _trailerTile = button; _ = OpenTrailerAsync(trailer); };
        return button;
    }

    private void StopTrailerPreviews() { } // the tiles show only the poster now (an HLS stream needs a web view: too heavy for a preview)

    /// <summary>Creates the web view of the player on first use (its own profile folder and flags: sound without a click, streams from any host).</summary>
    private Task<bool> EnsureTrailerWebAsync() => _trailerReady ??= StartTrailerWebAsync();

    private async Task<bool> StartTrailerWebAsync()
    {
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XenonLauncher", "trailer-web");
            var options = new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required --disable-web-security --disable-features=msSmartScreenProtection");
            var env = await CoreWebView2Environment.CreateAsync(null, folder, options);
            var web = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.Black, Focusable = true };
            TrailerOverlay.Children.Insert(0, web);
            await web.EnsureCoreWebView2Async(env);
            web.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            web.CoreWebView2.Settings.AreDevToolsEnabled = false;
            web.CoreWebView2.Settings.IsStatusBarEnabled = false;
            web.CoreWebView2.Settings.IsZoomControlEnabled = false;
            web.CoreWebView2.WebMessageReceived += (_, e) =>
            {
                var message = e.TryGetWebMessageAsString();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!TrailerOpen) return;
                    if (message == "close" || message == "ended") CloseTrailer();
                    else if (message == "failed") { CloseTrailer(); Say("Não consegui reproduzir o trailer."); }
                }));
            };
            var navigated = new TaskCompletionSource();
            web.CoreWebView2.NavigationCompleted += (_, _) => navigated.TrySetResult();
            web.NavigateToString(TrailerPage());
            await navigated.Task.WaitAsync(TimeSpan.FromSeconds(10));
            _trailerWeb = web;
            return true;
        }
        catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or InvalidOperationException or System.Runtime.InteropServices.COMException or IOException or TimeoutException or ArgumentException)
        {
            XboxMode.Note("Player de trailer indisponível: " + ex.Message);
            _trailerReady = null;
            return false;
        }
    }

    private static string TrailerPage()
    {
        var hls = "";
        try
        {
            var info = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/hls.min.js"));
            if (info is not null) { using var reader = new StreamReader(info.Stream); hls = reader.ReadToEnd().Replace("</script", "<\\/script", StringComparison.OrdinalIgnoreCase); }
        }
        catch (Exception ex) when (ex is IOException or IndexOutOfRangeException) { }
        return @"<!doctype html><html><head><meta charset='utf-8'><style>
html,body{margin:0;height:100%;background:#000;overflow:hidden;cursor:none}
video{width:100vw;height:100vh;object-fit:contain;background:#000}
#h{position:fixed;left:0;right:0;bottom:28px;text-align:center;font:18px 'Segoe UI',sans-serif;color:#ccc;text-shadow:0 1px 6px #000;transition:opacity .6s}
</style></head><body><video id='v' autoplay playsinline></video><div id='h'></div>
<script>" + hls + @"</script>
<script>
var v=document.getElementById('v'),h=document.getElementById('h'),hls=null,t=null;
function post(m){try{window.chrome.webview.postMessage(m)}catch(e){}}
function stop(){try{if(hls){hls.destroy();hls=null}v.pause();v.removeAttribute('src');v.load()}catch(e){}}
window.xenon={
 play:function(u,hint){stop();h.textContent=hint;h.style.opacity=1;clearTimeout(t);t=setTimeout(function(){h.style.opacity=0},5000);
  if(u.indexOf('.m3u8')>=0&&window.Hls&&Hls.isSupported()){hls=new Hls({maxBufferLength:20});
   hls.on(Hls.Events.ERROR,function(e,d){if(d&&d.fatal)post('failed')});hls.loadSource(u);hls.attachMedia(v);}
  else if(u.indexOf('.mpd')>=0){post('failed');return}
  else{v.src=u}
  v.volume=0.8;v.muted=false;var p=v.play();if(p&&p.catch)p.catch(function(){});},
 toggle:function(){if(v.paused)v.play();else v.pause();},
 seek:function(s){v.currentTime=Math.max(0,Math.min(v.duration||1e9,v.currentTime+s));},
 stop:stop};
v.onended=function(){post('ended')};
v.onerror=function(){if(!hls&&v.getAttribute('src'))post('failed')};
document.onkeydown=function(e){
 if(e.key==='Escape'||e.key==='Backspace'){post('close')}
 else if(e.key===' '||e.key==='Enter'){xenon.toggle()}
 else if(e.key==='ArrowLeft'){xenon.seek(-10)}
 else if(e.key==='ArrowRight'){xenon.seek(10)}
 e.preventDefault();};
</script></body></html>";
    }

    private void Script(string code)
    {
        try { _trailerWeb?.CoreWebView2?.ExecuteScriptAsync(code); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { }
    }

    private async Task OpenTrailerAsync(GameTrailer trailer)
    {
        if (TrailerOpen) return;
        _trailerIdle?.Stop();
        TrailerOverlay.Visibility = Visibility.Visible;
        if (!await EnsureTrailerWebAsync() || _trailerWeb is null) { CloseTrailer(); Say("Não consegui abrir o trailer (falta o WebView2 do Windows)."); return; }
        if (!TrailerOpen) return; // closed while the player was starting
        var hint = AppTexts.T("A pausa   ·   ◀ ▶ avançam   ·   B fecha");
        Script($"xenon.play({JsonSerializer.Serialize(trailer.VideoUrl)},{JsonSerializer.Serialize(hint)})");
        try { _trailerWeb.Focus(); } catch (InvalidOperationException) { }
    }

    private void CloseTrailer()
    {
        Script("xenon.stop()");
        TrailerOverlay.Visibility = Visibility.Collapsed;
        ScheduleTrailerRelease();
        // the web view held the keyboard focus (and the window's): take it back, then put the selector on the trailer tile again
        Focus();
        var tile = _trailerTile;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (tile is { IsVisible: true, IsLoaded: true }) { tile.Focus(); Keyboard.Focus(tile); }
            else EnsureFocus();
        }), System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>The web view is several Edge processes (100 MB or more): a minute after the trailer closed it is released, and made again on the next one.</summary>
    private void ScheduleTrailerRelease()
    {
        _trailerIdle ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(45) };
        _trailerIdle.Tick -= OnTrailerIdle;
        _trailerIdle.Tick += OnTrailerIdle;
        _trailerIdle.Stop();
        _trailerIdle.Start();
    }

    private void OnTrailerIdle(object? sender, EventArgs e)
    {
        _trailerIdle?.Stop();
        if (TrailerOpen) return;
        var web = _trailerWeb;
        if (web is null) return;
        _trailerWeb = null;
        _trailerReady = null;
        try { TrailerOverlay.Children.Remove(web); web.Dispose(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { }
        XboxMode.Note("Player de trailer liberado (memória devolvida).");
        _ = Task.Delay(1500).ContinueWith(_ => TrimMemory(), TaskScheduler.Default);
    }

    private void SeekTrailer(double seconds) => Script($"xenon.seek({seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)})");

    private void TogglePauseTrailer() => Script("xenon.toggle()");

    private void HandleTrailerButton(GamepadButton button)
    {
        switch (button)
        {
            case GamepadButton.B: CloseTrailer(); break;
            case GamepadButton.A: TogglePauseTrailer(); break;
            case GamepadButton.Left: SeekTrailer(-10); break;
            case GamepadButton.Right: SeekTrailer(10); break;
        }
    }
}
