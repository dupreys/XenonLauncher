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

    /// <summary>
    /// Memory Windows can still promise (bytes): RAM + the page file at the size it can grow to, minus what everything holds. A page file
    /// managed by Windows grows on its own up to 3x the RAM (and 1/8 of the drive) while the drive has room, so its current size is not the
    /// limit. Same calculation as Scarlett's QuickResume.FreeCommit.
    /// </summary>
    public static long FreeCommitBytes()
    {
        var m = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref m)) return long.MaxValue;
        long used = (long)(m.TotalPageFile - m.AvailPageFile);
        long limit = (long)m.TotalPageFile;
        if (AutoPageFile.Value)
        {
            try
            {
                var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
                long ram = (long)m.TotalPhys;
                long pfNow = Math.Max(0, (long)m.TotalPageFile - ram);
                long pfMax = Math.Min(3 * ram, drive.TotalSize / 8);
                pfMax = Math.Min(pfMax, pfNow + Math.Max(0, drive.AvailableFreeSpace - (2L << 30))); // keep 2 GB of the drive free
                limit = ram + Math.Max(pfNow, pfMax);
            }
            catch (Exception) { }
        }
        return limit - used;
    }

    private static readonly Lazy<bool> AutoPageFile = new(() =>
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management");
            if (key?.GetValue("PagingFiles") is string[] files) return files.Any(f => f.TrimStart().StartsWith("?:", StringComparison.Ordinal));
        }
        catch (Exception) { }
        return false;
    });

    /// <summary>Memory the game's processes hold (private bytes): what closing it gives back.</summary>
    public static long CommitOf(string folder)
    {
        long sum = 0;
        foreach (var p in Targets(folder))
        {
            try { sum += p.PrivateMemorySize64; } catch (Exception) { }
            finally { p.Dispose(); }
        }
        return sum;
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

    /// <summary>
    /// Freezes the game's processes. Returns false when the process that holds the game's window could not be frozen: the others, already
    /// frozen by this call, are then unfrozen again, so the game is never left half-frozen (it stays running, only muted).
    /// </summary>
    public static bool Suspend(string folder)
    {
        var targets = Targets(folder);
        XboxMode.Note("Processos pausados: " + string.Join(", ", targets.Select(p => $"{p.ProcessName}({p.Id})")));
        var done = new List<int>();
        var windowFailed = false;
        foreach (var p in targets)
        {
            try
            {
                if (Frozen.ContainsKey(p.Id) || Suspended.Contains(p.Id)) continue;
                var hasWindow = false;
                try { hasWindow = p.MainWindowHandle != IntPtr.Zero; } catch (Exception) { }
                if (TryFreeze(p.Id, out var state)) { Frozen[p.Id] = state; done.Add(p.Id); continue; }
                var handle = OpenProcess(SuspendResume, false, p.Id);
                if (handle != IntPtr.Zero)
                {
                    try { if (NtSuspendProcess(handle) >= 0) { Suspended.Add(p.Id); done.Add(p.Id); continue; } } finally { CloseHandle(handle); }
                }
                if (hasWindow) windowFailed = true;
            }
            catch (Exception) { /* a process that just ended */ }
        }
        foreach (var p in targets) p.Dispose();
        if (!windowFailed) return true;

        XboxMode.Note("Pausa: o processo da janela não congelou; descongelando o resto.");
        foreach (var pid in done)
        {
            try
            {
                if (Frozen.Remove(pid, out var state)) { state.Dispose(); continue; }
                if (!Suspended.Remove(pid)) continue;
                var handle = OpenProcess(SuspendResume, false, pid);
                if (handle == IntPtr.Zero) continue;
                try { NtResumeProcess(handle); } finally { CloseHandle(handle); }
            }
            catch (Exception) { }
        }
        return false;
    }

    /// <summary>
    /// The launcher is closing (or switching mode) with games paused: their freeze is turned into a plain process suspend, which outlives the
    /// launcher, and the processes are listed so the next window can take them over. Returns pid + start time of each one.
    /// </summary>
    public static List<(int Pid, long Start)> Persist(string folder)
    {
        var list = new List<(int, long)>();
        foreach (var p in Targets(folder))
        {
            try
            {
                var wasFrozen = Frozen.Remove(p.Id, out var state);
                if (wasFrozen)
                {
                    var handle = OpenProcess(SuspendResume, false, p.Id);
                    if (handle != IntPtr.Zero)
                    {
                        try { if (NtSuspendProcess(handle) >= 0) Suspended.Add(p.Id); } finally { CloseHandle(handle); }
                    }
                    state!.Dispose(); // thaws the state-change freeze: the plain suspend now holds the process
                }
                if (Suspended.Contains(p.Id)) list.Add((p.Id, p.StartTime.ToFileTimeUtc()));
            }
            catch (Exception) { }
            finally { p.Dispose(); }
        }
        return list;
    }

    /// <summary>Processes that were left suspended by an earlier window: resuming them works as for any paused game.</summary>
    public static void Adopt(IEnumerable<int> pids) { foreach (var pid in pids) Suspended.Add(pid); }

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


    // ---- Diagnostics: why does a paused game end? (after Scarlett's FrozenGameTrace) ----------------------------------------------
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(IntPtr process, out uint code);

    /// <summary>The process ids of the game now (to find out later how each one ended).</summary>
    public static List<int> PidsOf(string folder)
    {
        var ids = new List<int>();
        foreach (var p in Targets(folder)) { ids.Add(p.Id); p.Dispose(); }
        return ids;
    }

    /// <summary>One line for the log: how many processes are there, how many threads still run (a frozen game has none) and the CPU time they used.</summary>
    public static string Describe(string folder)
    {
        var targets = Targets(folder);
        if (targets.Count == 0) return "nenhum processo";
        int threads = 0, running = 0;
        double cpu = 0;
        foreach (var p in targets)
        {
            try
            {
                cpu += p.TotalProcessorTime.TotalSeconds;
                foreach (System.Diagnostics.ProcessThread t in p.Threads)
                {
                    threads++;
                    if (!(t.ThreadState == System.Diagnostics.ThreadState.Wait && t.WaitReason == System.Diagnostics.ThreadWaitReason.Suspended)) running++;
                }
            }
            catch (Exception) { }
            finally { p.Dispose(); }
        }
        return $"{targets.Count} processo(s), {threads} threads ({running} rodando), CPU {cpu:0.0} s";
    }

    /// <summary>How the processes of a game that ended finished (exit code), when Windows still lets us read it.</summary>
    public static string ExitInfo(IEnumerable<int> pids)
    {
        var parts = new List<string>();
        foreach (var pid in pids)
        {
            var h = OpenProcess(0x1000, false, pid); // QUERY_LIMITED_INFORMATION
            if (h == IntPtr.Zero) { parts.Add($"{pid}: sumiu"); continue; }
            try { parts.Add(GetExitCodeProcess(h, out var code) ? (code == 259 ? $"{pid}: ainda vivo" : $"{pid}: saída 0x{code:X8}") : $"{pid}: ?"); }
            finally { CloseHandle(h); }
        }
        return parts.Count == 0 ? "sem processos conhecidos" : string.Join("; ", parts);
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
