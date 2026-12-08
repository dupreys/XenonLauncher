using System.Diagnostics;
using System.IO;
using System.Text.Json;
using XenonLauncher.Core.Settings;

namespace XenonLauncher.App;

/// <summary>The paused games, kept in a file so a mode switch (or a restart of the launcher) does not lose them. Each process is checked
/// by id and start time before it is taken over again, like Scarlett's SuspendedGame.</summary>
internal static class QuickResumeStore
{
    public sealed class Saved
    {
        public string Key { get; set; } = "";
        public string Folder { get; set; } = "";
        public DateTime Started { get; set; }
        public long CommitBytes { get; set; }
        public List<int> Pids { get; set; } = new();
        public List<long> Starts { get; set; } = new();
    }

    private static string FilePath => Path.Combine(SettingsStore.DefaultDirectory, "quickresume.json");

    public static void Save(IEnumerable<Saved> entries)
    {
        try
        {
            var list = entries.Where(e => e.Pids.Count > 0).ToList();
            if (list.Count == 0) { if (File.Exists(FilePath)) File.Delete(FilePath); return; }
            Directory.CreateDirectory(SettingsStore.DefaultDirectory);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(list));
        }
        catch (Exception) { }
    }

    /// <summary>Reads the file (and deletes it: the window that takes the games over saves them again when it closes) and keeps only
    /// the processes that are still the same ones.</summary>
    public static List<Saved> TakeAlive()
    {
        var result = new List<Saved>();
        try
        {
            if (!File.Exists(FilePath)) return result;
            var list = JsonSerializer.Deserialize<List<Saved>>(File.ReadAllText(FilePath)) ?? new();
            File.Delete(FilePath);
            foreach (var entry in list)
            {
                var pids = new List<int>();
                for (var i = 0; i < entry.Pids.Count && i < entry.Starts.Count; i++)
                {
                    try
                    {
                        using var p = Process.GetProcessById(entry.Pids[i]);
                        if (p.StartTime.ToFileTimeUtc() == entry.Starts[i]) pids.Add(entry.Pids[i]);
                    }
                    catch (Exception) { }
                }
                if (pids.Count == 0) continue;
                entry.Pids = pids;
                result.Add(entry);
            }
        }
        catch (Exception) { }
        return result;
    }
}
