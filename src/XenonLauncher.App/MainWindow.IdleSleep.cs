using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using XenonLauncher.Core;
using XenonLauncher.Core.Settings;

namespace XenonLauncher.App;

// Sleep when idle (Settings > Sistema): after the chosen time without a key, mouse movement or controller input (separate times on battery and
// plugged in) a notice counts down 30 s over everything; any input cancels it. At 0 the PC goes to sleep, and the open games are paused first
// by the "Pausar jogos ao dormir" step. Something asking Windows to keep the screen on (a video) holds the sleep off, unless a game is open.
public partial class MainWindow
{
    private const int IdleWarningSeconds = 30;
    private readonly DispatcherTimer _idleLook = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly DispatcherTimer _idleCount = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private IdleSleepNotice? _idleNotice;
    private long _idleRestartedAt;     // the idle time counts from no earlier than this (start, a wake, a cancel)
    private long _idleNoticeAt;        // when the notice began (0: none)
    private long _idleCancelledAt;     // when input last cancelled it
    private DateTime _idleLookWall = DateTime.UtcNow;

    [StructLayout(LayoutKind.Sequential)] private struct LastInput { public uint Size, Time; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput info);
    [DllImport("powrprof.dll")] private static extern int CallNtPowerInformation(int level, IntPtr input, int inputSize, out uint output, int outputSize);
    [StructLayout(LayoutKind.Sequential)] private struct PowerStatus { public byte AcLine, BatteryFlag, BatteryLife, SystemFlag; public int LifeTime, FullLifeTime; }
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out PowerStatus status);

    private static string IdleChoiceName(int minutes) =>
        minutes == 0 ? "Desligado" : minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes} min";

    private static int NextIdleChoice(int minutes)
    {
        var list = AppSettings.IdleSleepChoices;
        return list[(Array.IndexOf(list, minutes) + 1) % list.Length];
    }

    private void InitIdleSleep()
    {
        _idleRestartedAt = Environment.TickCount64;
        _idleLook.Tick += (_, _) => IdleLook();
        _idleCount.Tick += (_, _) => IdleCount();
        _idleLook.Start();
    }

    /// <summary>Milliseconds since the last key, mouse move or controller input.</summary>
    private long IdleMilliseconds()
    {
        var now = Environment.TickCount64;
        var idle = now - _idleRestartedAt;
        var info = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
        if (GetLastInputInfo(ref info)) idle = Math.Min(idle, unchecked((uint)Environment.TickCount - info.Time));
        if (_pad.LastActivityTick > 0) idle = Math.Min(idle, now - _pad.LastActivityTick);
        return Math.Max(idle, 0);
    }

    private int IdleMinutes()
    {
        var onBattery = GetSystemPowerStatus(out var status) && status.AcLine == 0;
        return onBattery ? Cfg.IdleSleepBattery : Cfg.IdleSleepPlugged;
    }

    private static bool DisplayRequired()
    {
        try { return CallNtPowerInformation(16 /* SystemExecutionState */, IntPtr.Zero, 0, out var state, sizeof(uint)) == 0 && (state & 0x2 /* ES_DISPLAY_REQUIRED */) != 0; }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    private bool GameIsOpen() => _runs.Values.Any(r => !r.IsApp && r.Running && !r.Suspended && !r.Stopping);

    private bool DisplayHolds() => DisplayRequired() && !GameIsOpen();

    private void IdleLook()
    {
        var wall = DateTime.UtcNow;
        var woke = wall - _idleLookWall > TimeSpan.FromSeconds(30); // the timer stood still: the PC was asleep
        _idleLookWall = wall;
        if (woke) { _idleRestartedAt = Environment.TickCount64; XboxMode.Note("Sono por inatividade: o PC acordou; contando de novo."); return; }
        if (_idleNoticeAt != 0) return;
        var minutes = IdleMinutes();
        if (minutes <= 0) return;
        if (IdleMilliseconds() < minutes * 60_000L) return;
        if (DisplayHolds()) return; // a video is playing, for example
        _idleNoticeAt = Environment.TickCount64;
        XboxMode.Note($"Sono por inatividade: {minutes} min sem atividade; dormindo em {IdleWarningSeconds} s se nada for apertado.");
        _idleNotice ??= new IdleSleepNotice();
        _idleNotice.Update(IdleWarningSeconds, 1);
        _idleCount.Start();
    }

    private void IdleCount()
    {
        if (_idleNoticeAt == 0) { _idleCount.Stop(); return; }
        var elapsed = (Environment.TickCount64 - _idleNoticeAt) / 1000.0;
        // input after the notice began (the idle time is shorter than the notice is old) cancels it
        if (IdleMilliseconds() < (Environment.TickCount64 - _idleNoticeAt) - 400) { CancelIdleNotice("atividade"); return; }
        if (IdleMinutes() <= 0) { CancelIdleNotice("desligado"); return; }
        var left = (int)Math.Ceiling(IdleWarningSeconds - elapsed);
        if (left > 0) { _idleNotice?.Update(left, left / (double)IdleWarningSeconds); return; }
        if (DisplayHolds()) { CancelIdleNotice("algo pede para manter a tela ligada"); return; }

        _idleCount.Stop();
        _idleNoticeAt = 0;
        CloseIdleNotice();
        _idleRestartedAt = Environment.TickCount64;
        XboxMode.Note("Sono por inatividade: nada foi apertado; dormindo.");
        _ = Task.Run(() => SetSuspendState(false, false, false)); // OnPowerMode pauses the open games on the way
    }

    private void CancelIdleNotice(string why)
    {
        XboxMode.Note("Sono por inatividade cancelado: " + why);
        _idleCount.Stop();
        _idleNoticeAt = 0;
        _idleCancelledAt = Environment.TickCount64;
        _idleRestartedAt = _idleCancelledAt;
        CloseIdleNotice();
    }

    private void CloseIdleNotice()
    {
        try { _idleNotice?.Hide(); } catch (InvalidOperationException) { }
    }

    /// <summary>A controller press that cancels the notice (or came right after it did) is not also taken as a press on the launcher.</summary>
    private bool IdleNoticeTakesPress()
    {
        if (_idleNoticeAt != 0) { Dispatcher.BeginInvoke(new Action(() => CancelIdleNotice("controle"))); return true; }
        return _idleCancelledAt != 0 && Environment.TickCount64 - _idleCancelledAt < 600;
    }
}
