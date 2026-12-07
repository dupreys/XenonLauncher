using System.IO;
using System.Media;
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

    private static void Load()
    {
        _loaded = true;
        Players.Clear();
        foreach (var name in new[] { "move", "select", "back", "tab", "open" })
        {
            try
            {
                var info = Application.GetResourceStream(new Uri($"pack://application:,,,/Assets/Sounds/{name}.wav"));
                if (info is null) continue;
                var ms = new MemoryStream();
                info.Stream.CopyTo(ms);
                ApplyGain(ms.GetBuffer(), (int)ms.Length);
                ms.Position = 0;
                var player = new SoundPlayer(ms);
                player.Load();
                Players[name] = player;
            }
            catch { /* no sound is better than a crash */ }
        }
    }

    /// <summary>Scales the 16-bit samples after the 44-byte WAV header.</summary>
    private static void ApplyGain(byte[] data, int length)
    {
        if (Math.Abs(_gain - 1) < 0.005) return;
        for (var i = 44; i + 1 < length; i += 2)
        {
            var sample = (short)(data[i] | (data[i + 1] << 8));
            var scaled = (short)Math.Clamp((int)(sample * _gain), short.MinValue, short.MaxValue);
            data[i] = (byte)(scaled & 0xFF);
            data[i + 1] = (byte)((scaled >> 8) & 0xFF);
        }
    }

    private static long _lastTick;

    public static void Play(string name)
    {
        if (!Enabled) return;
        var now = Environment.TickCount64;
        if (name == "move" && now - _lastTick < 70) return; // a held direction repeats fast: one click per moment, not a burst
        _lastTick = now;
        try
        {
            if (!_loaded) Load();
            if (Players.TryGetValue(name, out var p)) p.Play();
        }
        catch { }
    }
}
