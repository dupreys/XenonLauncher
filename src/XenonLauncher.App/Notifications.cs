using System.IO;
using System.Text.Json;
using XenonLauncher.Core.Settings;

namespace XenonLauncher.App;

/// <summary>One line of the bell panel.</summary>
internal sealed class Note
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public string Glyph { get; set; } = "";
    public DateTimeOffset Time { get; set; } = DateTimeOffset.Now;
    public bool Read { get; set; }
}

/// <summary>Notifications of the launcher itself (new games, covers updated). Saved in %AppData%\XenonLauncher.</summary>
internal sealed class NotificationStore
{
    private const int Max = 60;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static string NotesFile => Path.Combine(SettingsStore.DefaultDirectory, "notifications.json");
    private static string KnownFile => Path.Combine(SettingsStore.DefaultDirectory, "known-games.json");

    public List<Note> Items { get; private set; } = new();

    public int Unread => Items.Count(n => !n.Read);

    public void Load()
    {
        try
        {
            if (File.Exists(NotesFile)) Items = JsonSerializer.Deserialize<List<Note>>(File.ReadAllText(NotesFile)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { Items = new(); }
    }

    public void Add(string title, string text, string glyph)
    {
        Items.Insert(0, new Note { Title = title, Text = text, Glyph = glyph });
        if (Items.Count > Max) Items.RemoveRange(Max, Items.Count - Max);
        Save();
    }

    public void MarkAllRead()
    {
        foreach (var n in Items) n.Read = true;
        Save();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.DefaultDirectory);
            File.WriteAllText(NotesFile, JsonSerializer.Serialize(Items, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Keys of the games seen in earlier runs; null on the very first run.</summary>
    public HashSet<string>? LoadKnown()
    {
        try
        {
            return File.Exists(KnownFile) ? JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(KnownFile)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public void SaveKnown(HashSet<string> keys)
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.DefaultDirectory);
            File.WriteAllText(KnownFile, JsonSerializer.Serialize(keys));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static string Ago(DateTimeOffset time)
    {
        var span = DateTimeOffset.Now - time;
        if (span.TotalMinutes < 1) return "agora";
        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes}min";
        if (span.TotalDays < 1) return $"{(int)span.TotalHours}h";
        if (span.TotalDays < 30) return $"{(int)span.TotalDays}d";
        return $"{(int)(span.TotalDays / 30)}mo";
    }
}
