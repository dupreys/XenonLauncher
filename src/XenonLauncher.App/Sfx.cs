using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Windows;

namespace XenonLauncher.App;

/// <summary>Short interface sounds (move, select, back, tab, open), generated for Xenon. They fail silently if anything is missing.</summary>
internal static class Sfx
{
    private static readonly Dictionary<string, SoundPlayer> Players = new();
    private static bool _loaded;
    public static bool Enabled { get; set; } = true;
    private static double _gain = 0.8;

    /// <summary>Volume of the clicks (0 to 1). The gain is baked into the samples, because SoundPlayer has no volume of its own.</summary>
    public static void SetVolume(double volume)
    {
        var gain = Math.Clamp(volume * 1.6, 0, 1);
        if (Math.Abs(gain - _gain) < 0.005) return;
        _gain = gain;
        _loaded = false; // reloaded with the new gain on the next sound
    }

    private static readonly Dictionary<string, byte[]> Samples = new();
    private static readonly object LoadLock = new();
    private static volatile bool _loading;

    /// <summary>Reads the sounds off the interface thread (the first click and a volume change used to freeze it for a moment).</summary>
    private static void Load()
    {
        if (_loading) return;
        _loading = true;
        _loaded = true;
        var gain = _gain;
        Task.Run(() =>
        {
            lock (LoadLock)
            {
                var players = new Dictionary<string, SoundPlayer>();
                var samples = new Dictionary<string, byte[]>();
                foreach (var name in new[] { "move", "select", "back", "tab", "open", "achievement" })
                {
                    try
                    {
                        var info = Application.GetResourceStream(new Uri($"pack://application:,,,/Assets/Sounds/{name}.wav"));
                        if (info is null) continue;
                        var ms = new MemoryStream();
                        info.Stream.CopyTo(ms);
                        var bytes = ms.ToArray();
                        ApplyGain(bytes, bytes.Length, gain);
                        samples[name] = bytes;
                        var player = new SoundPlayer(new MemoryStream(bytes));
                        player.Load();
                        players[name] = player;
                    }
                    catch { /* no sound is better than a crash */ }
                }
                lock (Players) { Players.Clear(); foreach (var p in players) Players[p.Key] = p.Value; }
                lock (Samples) { Samples.Clear(); foreach (var p in samples) Samples[p.Key] = p.Value; }
                WaveOut.Prepare(samples);
                _loading = false;
            }
        });
    }

    /// <summary>Scales the 16-bit samples after the 44-byte WAV header.</summary>
    private static void ApplyGain(byte[] data, int length, double gain)
    {
        if (Math.Abs(gain - 1) < 0.005) return;
        for (var i = 44; i + 1 < length; i += 2)
        {
            var sample = (short)(data[i] | (data[i + 1] << 8));
            var scaled = (short)Math.Clamp((int)(sample * gain), short.MinValue, short.MaxValue);
            data[i] = (byte)(scaled & 0xFF);
            data[i + 1] = (byte)((scaled >> 8) & 0xFF);
        }
    }

    private static long _lastTick;

    /// <summary>Loads the sounds in the background, so the first one (an achievement, say) is not lost.</summary>
    public static void Warm() { if (!_loaded) Load(); }

    public static void Play(string name)
    {
        if (!Enabled && name != "achievement") return; // the unlock sound is not a navigation click
        var now = Environment.TickCount64;
        if (name == "move" && now - _lastTick < 70) return; // a held direction repeats fast: one click per moment, not a burst
        _lastTick = now;
        try
        {
            if (!_loaded) { Load(); return; }
            if (_loading) return;
            byte[]? data;
            lock (Samples) Samples.TryGetValue(name, out data);
            // the sound card stays open and clicks queue one after another: nothing is cut and nothing is reopened at every click
            if (data is not null && WaveOut.Play(data, name == "move")) return;
            SoundPlayer? p;
            lock (Players) Players.TryGetValue(name, out p);
            p?.Play();
        }
        catch { }
    }
}

/// <summary>One waveOut device kept open: every click is written to it and plays in order, on the sound card's own thread.</summary>
internal static class WaveOut
{
    private static IntPtr _device;
    private static bool _failed;
    private static readonly object Gate = new();
    private static readonly List<(IntPtr Header, GCHandle Data)> Busy = new();
    private const int HeaderSize = 48;

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Format { public ushort Tag, Channels; public uint Rate, BytesPerSecond; public ushort Align, Bits, Extra; }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Header { public IntPtr Data; public uint Length, Recorded; public IntPtr User; public uint Flags, Loops; public IntPtr Next, Reserved; }

    [System.Runtime.InteropServices.DllImport("winmm.dll")] private static extern int waveOutOpen(out IntPtr device, int id, ref Format format, IntPtr callback, IntPtr instance, int flags);
    [System.Runtime.InteropServices.DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(IntPtr device, IntPtr header, int size);
    [System.Runtime.InteropServices.DllImport("winmm.dll")] private static extern int waveOutUnprepareHeader(IntPtr device, IntPtr header, int size);
    [System.Runtime.InteropServices.DllImport("winmm.dll")] private static extern int waveOutWrite(IntPtr device, IntPtr header, int size);

    /// <summary>Opens the device with the format of the first sound (all of them share it).</summary>
    public static void Prepare(Dictionary<string, byte[]> samples)
    {
        lock (Gate)
        {
            if (_device != IntPtr.Zero || _failed || samples.Count == 0) return;
            try
            {
                var wav = samples.Values.First();
                if (wav.Length < 44) { _failed = true; return; }
                var format = new Format
                {
                    Tag = BitConverter.ToUInt16(wav, 20), Channels = BitConverter.ToUInt16(wav, 22), Rate = BitConverter.ToUInt32(wav, 24),
                    BytesPerSecond = BitConverter.ToUInt32(wav, 28), Align = BitConverter.ToUInt16(wav, 32), Bits = BitConverter.ToUInt16(wav, 34), Extra = 0,
                };
                if (format.Tag != 1 || samples.Values.Any(w => w.Length < 44 || BitConverter.ToUInt32(w, 24) != format.Rate || BitConverter.ToUInt16(w, 22) != format.Channels)) { _failed = true; return; }
                if (waveOutOpen(out _device, -1, ref format, IntPtr.Zero, IntPtr.Zero, 0) != 0) { _device = IntPtr.Zero; _failed = true; }
            }
            catch (Exception) { _failed = true; }
        }
    }

    /// <returns>False when the device is not available (the caller plays it the old way).</returns>
    public static bool Play(byte[] wav, bool skippable)
    {
        lock (Gate)
        {
            if (_device == IntPtr.Zero) return !_failed ? true : false;
            try
            {
                for (var i = Busy.Count - 1; i >= 0; i--)
                {
                    var h = Marshal.PtrToStructure<Header>(Busy[i].Header);
                    if ((h.Flags & 1) == 0) continue; // WHDR_DONE: still playing
                    waveOutUnprepareHeader(_device, Busy[i].Header, HeaderSize);
                    Marshal.FreeHGlobal(Busy[i].Header);
                    Busy[i].Data.Free();
                    Busy.RemoveAt(i);
                }
                if (skippable && Busy.Count >= 2) return true; // a burst of moves: the ones already queued are enough
                if (Busy.Count >= 8) return true;
                var copy = (byte[])wav.Clone();
                var data = GCHandle.Alloc(copy, GCHandleType.Pinned);
                var header = Marshal.AllocHGlobal(HeaderSize);
                Marshal.StructureToPtr(new Header { Data = data.AddrOfPinnedObject() + 44, Length = (uint)(copy.Length - 44) }, header, false);
                if (waveOutPrepareHeader(_device, header, HeaderSize) != 0 || waveOutWrite(_device, header, HeaderSize) != 0)
                {
                    Marshal.FreeHGlobal(header); data.Free();
                    return false;
                }
                Busy.Add((header, data));
                return true;
            }
            catch (Exception) { return false; }
        }
    }
}
