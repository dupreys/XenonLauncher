using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using NAudio.CoreAudioApi;

namespace XenonLauncher.App;

/// <summary>Pauses a running game the way a console does when you open its menu: its processes are frozen (no CPU, no GPU, no game logic)
/// and its audio is muted, so nothing is heard while the launcher or the menu is in front.</summary>
internal static class GameFreeze
{
    [DllImport("ntdll.dll")] private static extern int NtSuspendProcess(IntPtr process);
    [DllImport("ntdll.dll")] private static extern int NtResumeProcess(IntPtr process);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

    private const uint SuspendResume = 0x0800;

    private const int MaxProcesses = 25;

    // Windows 11's process freeze (as the Scarlett launcher does): closing the state handle thaws the process, even if the launcher dies.
    [DllImport("ntdll.dll")] private static extern int NtCreateProcessStateChange(out SafeFileHandle state, uint access, IntPtr attrs, SafeFileHandle process, ulong reserved);
    [DllImport("ntdll.dll")] private static extern int NtChangeProcessState(SafeFileHandle state, SafeFileHandle process, int change, IntPtr extra, nuint extraLength, ulong reserved);
    [DllImport("kernel32.dll", EntryPoint = "OpenProcess", SetLastError = true)] private static extern SafeFileHandle OpenProcessSafe(uint access, bool inherit, int pid);

    private static readonly Dictionary<int, SafeFileHandle> Frozen = new();
    private static readonly HashSet<int> Suspended = new();

    // ---- Quick Resume helpers (memory and anti-cheat), after Scarlett's QuickResume ----
    [DllImport("psapi.dll")] private static extern bool EmptyWorkingSet(IntPtr process);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtended;
    }

    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    /// <summary>Memory the system can still promise (RAM + page file): when it runs low, the oldest paused game is closed.</summary>
    public static ulong FreeCommitBytes()
    {
        var m = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref m) ? m.AvailPageFile : ulong.MaxValue;
    }

    /// <summary>Games with a kernel anti-cheat (Easy Anti-Cheat, BattlEye) cannot be frozen without being kicked: they are only muted.</summary>
    public static bool IsBlocked(string folder)
    {
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true }))
            {
                var name = Path.GetFileName(dir);
                if (name.StartsWith("EasyAntiCheat", StringComparison.OrdinalIgnoreCase) || name.StartsWith("BattlEye", StringComparison.OrdinalIgnoreCase)) return true;
            }
        }
        catch (Exception) { }
        return false;
    }

    /// <summary>Pushes the paused game's memory out of RAM (it comes back when the game wakes), so the next game has room.</summary>
    public static void Trim(string folder)
    {
        foreach (var p in Targets(folder))
        {
            try
            {
                var h = OpenProcess(0x0100 | 0x0400, false, p.Id); // SET_QUOTA | QUERY_INFORMATION
                if (h != IntPtr.Zero) { try { EmptyWorkingSet(h); } finally { CloseHandle(h); } }
            }
            catch (Exception) { }
            finally { p.Dispose(); }
        }
    }

    public static void Suspend(string folder)
    {
        var targets = Targets(folder);
        XboxMode.Note("Processos pausados: " + string.Join(", ", targets.Select(p => $"{p.ProcessName}({p.Id})")));
        foreach (var p in targets)
        {
            try
            {
                if (Frozen.ContainsKey(p.Id) || Suspended.Contains(p.Id)) continue;
                if (TryFreeze(p.Id, out var state)) { Frozen[p.Id] = state; continue; }
                var handle = OpenProcess(SuspendResume, false, p.Id);
                if (handle == IntPtr.Zero) continue;
                try { if (NtSuspendProcess(handle) >= 0) Suspended.Add(p.Id); } finally { CloseHandle(handle); }
            }
            catch (Exception) { /* a process that just ended */ }
            finally { p.Dispose(); }
        }
    }

    public static void Resume(string folder)
    {
        var targets = Targets(folder);
        XboxMode.Note("Processos liberados: " + string.Join(", ", targets.Select(p => $"{p.ProcessName}({p.Id})")));
        foreach (var p in targets)
        {
            try
            {
                if (Frozen.Remove(p.Id, out var state)) { state.Dispose(); continue; }
                if (!Suspended.Remove(p.Id)) continue;
                var handle = OpenProcess(SuspendResume, false, p.Id);
                if (handle == IntPtr.Zero) continue;
                try { NtResumeProcess(handle); } finally { CloseHandle(handle); }
            }
            catch (Exception) { }
            finally { p.Dispose(); }
        }
    }

    private static bool TryFreeze(int pid, out SafeFileHandle state)
    {
        state = new SafeFileHandle(IntPtr.Zero, true);
        try
        {
            using var process = OpenProcessSafe(0x0800 | 0x0200, false, pid); // SUSPEND_RESUME | SET_INFORMATION
            if (process.IsInvalid) return false;
            var status = NtCreateProcessStateChange(out state, 0x001F0001, IntPtr.Zero, process, 0);
            if (status >= 0)
            {
                status = NtChangeProcessState(state, process, 0, IntPtr.Zero, 0, 0);
                if (status >= 0) return true;
            }
            state?.Dispose();
            return false;
        }
        catch (Exception) { return false; } // the API does not exist on this Windows: the older suspend is used
    }

    /// <summary>The processes of the game's folder, without anything that must never be frozen: the launcher and what it started
    /// (its web view), and Windows itself. A folder that matches too many programs is not a game's folder: nothing is touched.</summary>
    private static List<System.Diagnostics.Process> Targets(string folder)
    {
        var list = MainWindow.FindProcesses(folder);
        var own = AppContext.BaseDirectory;
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var keep = new List<System.Diagnostics.Process>();
        foreach (var p in list)
        {
            string? path = null;
            try { path = p.MainModule?.FileName; } catch (Exception) { }
            var skip = p.ProcessName.StartsWith("msedgewebview2", StringComparison.OrdinalIgnoreCase)
                       || p.ProcessName.StartsWith("XenonLauncher", StringComparison.OrdinalIgnoreCase)
                       || p.ProcessName.Equals("dotnet", StringComparison.OrdinalIgnoreCase)
                       || (path is not null && (path.StartsWith(own, StringComparison.OrdinalIgnoreCase) || path.StartsWith(windows, StringComparison.OrdinalIgnoreCase)));
            if (skip) p.Dispose(); else keep.Add(p);
        }
        if (keep.Count > MaxProcesses)
        {
            XboxMode.Note($"Pausa recusada: a pasta {folder} tem {keep.Count} programas, parece larga demais.");
            foreach (var p in keep) p.Dispose();
            return new();
        }
        return keep;
    }


    /// <summary>Mutes (or unmutes) every audio session of the game's processes, on every sound device.</summary>
    public static void Mute(string folder, bool mute)
    {
        var ids = Targets(folder).Select(p => { var id = p.Id; p.Dispose(); return id; }).ToHashSet();
        if (ids.Count == 0) return;
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                try
                {
                    var sessions = device.AudioSessionManager.Sessions;
                    for (var i = 0; i < sessions.Count; i++)
                    {
                        var session = sessions[i];
                        if (ids.Contains((int)session.GetProcessID)) session.SimpleAudioVolume.Mute = mute;
                    }
                }
                catch (Exception) { /* a device that went away */ }
                finally { device.Dispose(); }
            }
        }
        catch (Exception) { /* no audio service: nothing to mute */ }
    }
}
