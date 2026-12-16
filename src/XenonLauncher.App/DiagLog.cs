using System.IO;
using System.Windows.Media;
using System.Windows.Threading;
using XenonLauncher.Core.Settings;

namespace XenonLauncher.App;

/// <summary>
/// Diagnostic mode (Settings > System): writes diagnostico.log in the data folder with what the launcher itself does while it is used: how long each
/// frame took, when the interface thread was stuck, when the garbage collector paused it and how much memory is in use. Only the moments that
/// matter are written (a slow frame, a stall, a long or full collection) and a one-line summary every 15 seconds, so the file stays small.
/// </summary>
internal static class DiagLog
{
    private static DispatcherTimer? _timer;
    private static bool _on;
    private static long _lastTicks, _frames, _slowFrames;
    private static double _maxFrame;
    private static DateTime _lastTick;
    private static int _gc0, _gc1, _gc2, _secondsSinceSummary;
    private static TimeSpan _pause;
    private static string _lastNote = "";
    private static Func<string>? _context;

    public static string LogPath => Path.Combine(SettingsStore.DefaultDirectory, "diagnostico.log");

    /// <summary>The text that tells where the person is (page, game in focus): it is written next to every slow moment.</summary>
    public static void SetContext(Func<string> context) => _context = context;

    public static void Apply(bool enabled)
    {
        if (enabled == _on) return;
        _on = enabled;
        if (enabled) Start(); else Stop();
    }

    private static void Start()
    {
        _gc0 = GC.CollectionCount(0); _gc1 = GC.CollectionCount(1); _gc2 = GC.CollectionCount(2);
        _pause = GC.GetTotalPauseDuration();
        _lastTicks = 0; _frames = _slowFrames = 0; _maxFrame = 0; _secondsSinceSummary = 0;
        _lastTick = DateTime.UtcNow;
        CompositionTarget.Rendering += OnRendering;
        _timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += OnTick;
        _timer.Start();
        Write("Diagnóstico ligado. Processador(es): " + Environment.ProcessorCount + ", GC: " + (System.Runtime.GCSettings.IsServerGC ? "servidor" : "estação") + ", tela " + ImageLoader.WallpaperWidth + " px de fundo.");
    }

    private static void Stop()
    {
        CompositionTarget.Rendering -= OnRendering;
        _timer?.Stop(); _timer = null;
        Write("Diagnóstico desligado.");
    }

    private static void OnRendering(object? sender, EventArgs e)
    {
        // WPF raises this once per rendered frame; the time between two is the frame time
        if (e is not RenderingEventArgs r) return;
        var ticks = r.RenderingTime.Ticks;
        if (_lastTicks != 0 && ticks != _lastTicks)
        {
            var ms = (ticks - _lastTicks) / 10000.0;
            _frames++;
            if (ms > _maxFrame) _maxFrame = ms;
            if (ms > 50) _slowFrames++;
        }
        _lastTicks = ticks;
    }

    private static void OnTick(object? sender, EventArgs e)
    {
        var now = DateTime.UtcNow;
        var late = (now - _lastTick).TotalMilliseconds - 1000; // the thread was not free to run a timer that should come every second
        _lastTick = now;

        var gc0 = GC.CollectionCount(0); var gc1 = GC.CollectionCount(1); var gc2 = GC.CollectionCount(2);
        var pauseNow = GC.GetTotalPauseDuration();
        var pauseMs = (pauseNow - _pause).TotalMilliseconds;
        var d0 = gc0 - _gc0; var d1 = gc1 - _gc1; var d2 = gc2 - _gc2;
        _gc0 = gc0; _gc1 = gc1; _gc2 = gc2; _pause = pauseNow;

        var notable = late > 120 || _maxFrame > 100 || pauseMs > 15 || d2 > 0;
        if (notable)
        {
            var info = GC.GetGCMemoryInfo();
            Write($"Momento lento: interface parada {Math.Max(0, late):F0} ms acima do normal, quadro mais lento {_maxFrame:F0} ms ({_slowFrames} acima de 50 ms em {_frames}), " +
                  $"coletor de lixo: {d0}/{d1}/{d2} (g0/g1/g2), pausa {pauseMs:F0} ms, última geração {info.Generation}{(info.Compacted ? " compactando" : "")}. {Memory()} | {Where()}");
        }
        _secondsSinceSummary++;
        if (_secondsSinceSummary >= 15)
        {
            _secondsSinceSummary = 0;
            Write($"Resumo: {Memory()} | coletas totais {gc0}/{gc1}/{gc2} | pausa total do coletor {pauseNow.TotalMilliseconds:F0} ms | {Where()}");
        }
        _frames = _slowFrames = 0; _maxFrame = 0;
    }

    private static string Memory()
    {
        var p = System.Diagnostics.Process.GetCurrentProcess();
        return $"memória: {p.WorkingSet64 / 1048576} MB em uso, {p.PrivateMemorySize64 / 1048576} MB privada, {GC.GetTotalMemory(false) / 1048576} MB gerenciada";
    }

    private static string Where()
    {
        try { return _context?.Invoke() ?? ""; }
        catch (Exception ex) when (ex is InvalidOperationException or NullReferenceException) { return ""; }
    }

    private static void Write(string text)
    {
        if (text == _lastNote) return;
        _lastNote = text;
        try
        {
            Directory.CreateDirectory(SettingsStore.DefaultDirectory);
            if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 400 * 1024) File.Delete(LogPath);
            File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
