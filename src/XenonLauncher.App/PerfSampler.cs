using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Diagnostics.Tracing.Session;

namespace XenonLauncher.App;

/// <summary>
/// What the performance overlay shows, read once a second while a game is in front: CPU, RAM and battery from Windows, the GPU load from the
/// "GPU Engine" counters and the frame rate from the DXGI Present events of the graphics trace (like Intel's PresentMon does). The frame
/// rate needs the one-time permission to read the trace: administrator, or the "Performance Log Users" group.
/// </summary>
internal static class PerfSampler
{
    internal sealed record Snapshot(double Fps, double FrameMs, int Cpu, int Gpu, int RamPercent, double RamUsedGb, double RamTotalGb, int Battery, bool Charging, string? FpsProblem);

    public static event Action<Snapshot>? Updated;

    private static readonly Guid Dxgi = new("ca11c036-0102-4a2d-a6ad-f03cfed5d3c9");
    private static readonly Guid D3D9 = new("783aca0a-790e-4d7f-8451-aa850511c6b9");
    private static readonly Guid DxgKrnl = new("802ec45a-1e99-4b83-9920-87c34cc0d8c8");
    private const int SourceDxgi = 0, SourceD3D9 = 1, SourceKrnl = 2;
    private static bool _krnlOn;
    private static DateTime _startedAt;
    private const string PerfLogUsers = "S-1-5-32-559";
    private const string SessionName = "XenonLauncherFps";
    private static readonly object Gate = new();
    private static CancellationTokenSource? _cts;
    private static string _folder = "";
    private static TraceEventSession? _session;
    // Present times as the trace stamped them (100 ns ticks): the events reach this process in bursts, so the time they arrive says nothing.
    // key: process id * 4 + where the present was seen (DXGI, Direct3D 9, or the graphics kernel for OpenGL / Vulkan / older games)
    private static readonly Dictionary<long, Queue<long>> Frames = new();
    private static readonly Dictionary<long, long> LastArrival = new();
    private static volatile string? _fpsProblem;

    public static bool FpsReady { get; } = CheckReady();

    private static bool CheckReady()
    {
        try
        {
            var id = System.Security.Principal.WindowsIdentity.GetCurrent();
            var principal = new System.Security.Principal.WindowsPrincipal(id);
            return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator) || id.Groups?.Any(g => g.Value == PerfLogUsers) == true;
        }
        catch (Exception) { return false; }
    }

    /// <summary>ok / setup (the one-time step is missing) / signin (done: it applies after signing in to Windows again).</summary>
    public static string FpsStatus => FpsReady ? "ok" : App.Settings.FpsSetupDone ? "signin" : "setup";

    /// <summary>One-time step: adds this account to "Performance Log Users" (Windows asks for the administrator).</summary>
    public static async Task<bool> SetupAsync()
    {
        var script = $"Add-LocalGroupMember -SID {PerfLogUsers} -Member '{Environment.UserDomainName}\\{Environment.UserName}' -ErrorAction SilentlyContinue; exit 0";
        try
        {
            using var p = await Task.Run(() => Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -WindowStyle Hidden -Command \"{script}\"")
            { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden }));
            if (p is null) return false;
            await p.WaitForExitAsync();
            if (p.ExitCode != 0) return false;
            App.Settings.FpsSetupDone = true;
            App.Store.Save(App.Settings);
            return true;
        }
        catch (System.ComponentModel.Win32Exception) { return false; } // the administrator prompt was declined
    }

    public static void Start(string gameFolder)
    {
        lock (Gate)
        {
            _folder = gameFolder;
            if (_cts is not null) return;
            _startedAt = DateTime.UtcNow; _krnlOn = false; _reported = false;
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _ = Task.Run(() => Loop(token));
            if (FpsReady) _ = Task.Run(RunTrace);
            else _fpsProblem = "setup";
        }
    }

    public static void Stop()
    {
        lock (Gate)
        {
            _cts?.Cancel();
            _cts = null;
            try { _session?.Dispose(); } catch (Exception) { }
            _session = null;
            lock (Frames) { Frames.Clear(); LastArrival.Clear(); }
        }
    }

    // ---- Frame rate ---------------------------------------------------------------------------------------------------

    private static void RunTrace()
    {
        try
        {
            try { TraceEventSession.GetActiveSession(SessionName)?.Stop(); } catch (Exception) { }
            using var session = new TraceEventSession(SessionName) { StopOnDispose = true };
            lock (Gate) _session = session;
            session.EnableProvider(Dxgi);
            session.EnableProvider(D3D9);
            session.Source.AllEvents += data =>
            {
                int source;
                if (data.ProviderGuid == Dxgi) { if ((int)data.ID != 42) return; source = SourceDxgi; } // Present_Start
                else if (data.ProviderGuid == D3D9) { if ((int)data.ID != 1) return; source = SourceD3D9; }
                else if (data.ProviderGuid == DxgKrnl) { if ((int)data.ID != 0xB2) return; source = SourceKrnl; } // Present_Info
                else return;
                var at = data.TimeStamp.Ticks;
                var key = ((long)data.ProcessID << 2) | (uint)source;
                lock (Frames)
                {
                    if (!Frames.TryGetValue(key, out var queue)) Frames[key] = queue = new Queue<long>();
                    if (queue.Count > 0 && at - queue.Last() < 20_000) return; // under 2 ms after the last one: the same frame seen twice
                    queue.Enqueue(at);
                    LastArrival[key] = Stopwatch.GetTimestamp();
                    while (queue.Count > 0 && at - queue.Peek() > 20_000_000) queue.Dequeue(); // keep 2 s
                }
            };
            _fpsProblem = null;
            session.Source.Process(); // returns when the session is disposed
        }
        catch (UnauthorizedAccessException) { _fpsProblem = "setup"; }
        catch (Exception) { _fpsProblem = "error"; }
    }

    private static (double Fps, double Ms) CurrentFps(HashSet<int> pids)
    {
        var now = Stopwatch.GetTimestamp();
        var bySource = new double[3];
        lock (Frames)
        {
            foreach (var pid in pids)
            {
                for (var source = 0; source < 3; source++)
                {
                    var key = ((long)pid << 2) | (uint)source;
                    if (!Frames.TryGetValue(key, out var queue) || queue.Count < 2) continue;
                    if (!LastArrival.TryGetValue(key, out var arrived) || now - arrived > Stopwatch.Frequency * 3 / 2) continue; // nothing new for 1.5 s: not presenting
                    var newest = queue.Last();
                    var recent = queue.Where(t => newest - t <= 10_000_000).ToArray(); // the last second of the game's own clock
                    if (recent.Length < 2) continue;
                    var span = (recent[^1] - recent[0]) / 10_000_000.0;
                    if (span >= 0.05) bySource[source] = Math.Max(bySource[source], (recent.Length - 1) / span);
                }
            }
        }
        // DXGI first; Direct3D 9 and the kernel's present events only when it saw nothing (they also fire for DXGI games)
        var best = bySource[SourceDxgi] > 0 ? bySource[SourceDxgi] : bySource[SourceD3D9] > 0 ? bySource[SourceD3D9] : bySource[SourceKrnl];
        best = Math.Min(best, 1000); // nothing real is above this
        if (best > 0 && !_reported) { _reported = true; XboxMode.Note($"FPS: fonte {(bySource[SourceDxgi] > 0 ? "DXGI" : bySource[SourceD3D9] > 0 ? "Direct3D 9" : "kernel gráfico")}"); }
        // Nothing from DXGI or Direct3D 9 after a few seconds (OpenGL, Vulkan, older games): ask the graphics kernel too (heavier, so only then)
        if (best <= 0 && !_krnlOn && pids.Count > 0 && DateTime.UtcNow - _startedAt > TimeSpan.FromSeconds(5))
        {
            _krnlOn = true;
            try { _session?.EnableProvider(DxgKrnl, Microsoft.Diagnostics.Tracing.TraceEventLevel.Verbose, ulong.MaxValue); XboxMode.Note("FPS: sem eventos DXGI/D3D9, ligando o kernel gráfico"); }
            catch (Exception) { }
        }
        return (best, best > 0 ? 1000 / best : 0);
    }

    private static bool _reported;

    // ---- The rest ---------------------------------------------------------------------------------------------------

    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref Mem status);
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out Power status);

    [StructLayout(LayoutKind.Sequential)]
    private struct Mem { public uint Length, Load; public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Power { public byte Ac, Flag, Percent, Saver; public int Left, Full; }

    private static long _lastIdle, _lastTotal;
    private static List<(string Name, PerformanceCounter Counter)> _gpu = new();
    private static DateTime _gpuListAt = DateTime.MinValue;
    private static string _gpuPids = "";

    private static async Task Loop(CancellationToken token)
    {
        _lastIdle = _lastTotal = 0;
        while (!token.IsCancellationRequested)
        {
            try
            {
                var folder = _folder;
                var pids = new HashSet<int>();
                foreach (var p in MainWindow.FindProcesses(folder)) { pids.Add(p.Id); p.Dispose(); }

                var cpu = ReadCpu();
                var mem = new Mem { Length = (uint)Marshal.SizeOf<Mem>() };
                GlobalMemoryStatusEx(ref mem);
                var total = mem.TotalPhys / 1073741824.0;
                var used = (mem.TotalPhys - mem.AvailPhys) / 1073741824.0;
                var battery = -1; var charging = false;
                if (GetSystemPowerStatus(out var power) && power.Flag != 128 && power.Percent <= 100) { battery = power.Percent; charging = power.Ac == 1; }
                var (fps, ms) = CurrentFps(pids);
                var snapshot = new Snapshot(fps, ms, cpu, ReadGpu(pids), (int)mem.Load, used, total, battery, charging, FpsReady ? _fpsProblem : "setup");
                if (!token.IsCancellationRequested) Updated?.Invoke(snapshot);
            }
            catch (Exception) { /* the next second tries again */ }
            try { await Task.Delay(1000, token); } catch (TaskCanceledException) { }
        }
        foreach (var (_, counter) in _gpu) counter.Dispose();
        _gpu = new();
    }

    private static int ReadCpu()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return -1;
        var total = kernel + user; // kernel time includes the idle time
        var dIdle = idle - _lastIdle; var dTotal = total - _lastTotal;
        _lastIdle = idle; _lastTotal = total;
        return dTotal <= 0 || dIdle < 0 ? 0 : (int)Math.Clamp(100.0 * (dTotal - dIdle) / dTotal, 0, 100);
    }

    /// <summary>GPU load: the 3D engines of the game's processes ("GPU Engine" counters, which need no special permission).</summary>
    private static int ReadGpu(HashSet<int> pids)
    {
        try
        {
            var key = string.Join(",", pids.OrderBy(p => p));
            if (DateTime.UtcNow - _gpuListAt > TimeSpan.FromSeconds(5) || key != _gpuPids)
            {
                _gpuListAt = DateTime.UtcNow; _gpuPids = key;
                foreach (var (_, c) in _gpu) c.Dispose();
                _gpu = new();
                var category = new PerformanceCounterCategory("GPU Engine");
                foreach (var name in category.GetInstanceNames())
                {
                    if (!name.Contains("engtype_3D", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!pids.Any(pid => name.StartsWith($"pid_{pid}_", StringComparison.OrdinalIgnoreCase))) continue;
                    try { var counter = new PerformanceCounter("GPU Engine", "Utilization Percentage", name, readOnly: true); counter.NextValue(); _gpu.Add((name, counter)); }
                    catch (Exception) { }
                }
            }
            double sum = 0;
            foreach (var (_, counter) in _gpu) { try { sum += counter.NextValue(); } catch (Exception) { } }
            return _gpu.Count == 0 ? -1 : (int)Math.Clamp(sum, 0, 100);
        }
        catch (Exception) { return -1; }
    }
}
