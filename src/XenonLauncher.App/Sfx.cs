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

    private static void Load()
    {
        _loaded = true;
        foreach (var name in new[] { "move", "select", "back", "tab", "open" })
        {
            try
            {
                var info = Application.GetResourceStream(new Uri($"pack://application:,,,/Assets/Sounds/{name}.wav"));
                if (info is null) continue;
                var ms = new MemoryStream();
                info.Stream.CopyTo(ms);
                ms.Position = 0;
                var player = new SoundPlayer(ms);
                player.Load();
                Players[name] = player;
            }
            catch { /* no sound is better than a crash */ }
        }
    }

    public static void Play(string name)
    {
        if (!Enabled) return;
        try
        {
            if (!_loaded) Load();
            if (Players.TryGetValue(name, out var p)) p.Play();
        }
        catch { }
    }
}
