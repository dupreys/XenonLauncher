using System.IO;
using XenonLauncher.Core.Settings;

namespace XenonLauncher.App;

/// <summary>
/// Modo Xbox (Experiência de Tela Cheia do Xbox): o programa "ponte" (pacote XenonLauncherFSE) abre o XenonLauncher com --xbox.
/// Nesse modo o launcher já nasce em tela cheia e escreve um pequeno registro (xbox-mode.log) para achar problemas de foco e controle.
/// </summary>
internal static class XboxMode
{
    public static bool Active { get; } = Environment.GetCommandLineArgs().Skip(1).Any(a => a.Equals("--xbox", StringComparison.OrdinalIgnoreCase));

    public static string LogPath => Path.Combine(SettingsStore.DefaultDirectory, "xbox-mode.log");

    private static readonly HashSet<string> Once = new();

    public static void Log(string text)
    {
        if (!Active) return;
        try
        {
            Directory.CreateDirectory(SettingsStore.DefaultDirectory);
            if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 200 * 1024) File.Delete(LogPath); // keep it small
            File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a log that can't be written is not worth a crash
        }
    }

    /// <summary>Writes a line to the same log whatever the mode (used for the pause of games, to find what was frozen).</summary>
    public static void Note(string text)
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.DefaultDirectory);
            if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 200 * 1024) File.Delete(LogPath);
            File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Writes the line only the first time this key is seen in this run.</summary>
    public static void LogOnce(string key, string text)
    {
        if (Active && Once.Add(key)) Log(text);
    }
}
