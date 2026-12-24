using System.IO.Compression;
using System.Text.Json;

namespace XenonLauncher.Core.Emulation;

/// <summary>
/// Installs an emulator as a portable copy (its own folder, its settings beside the program) from the emulator's official GitHub release.
/// Only emulators that are published as a .zip can be unpacked here (DuckStation, PPSSPP); the others come as .7z.
/// </summary>
public static class PortableInstall
{
    public sealed record Choice(string Id, string Name, string Repo, Func<string, bool> Asset, string Exe);

    public static readonly IReadOnlyList<Choice> Choices = new Choice[]
    {
        new("duckstation", "DuckStation", "stenzek/duckstation", n => n.Equals("duckstation-windows-x64-release.zip", StringComparison.OrdinalIgnoreCase), "duckstation-qt-x64-ReleaseLTCG.exe"),
        new("ppsspp", "PPSSPP", "hrydgard/ppsspp", n => n.StartsWith("PPSSPP-", StringComparison.OrdinalIgnoreCase) && n.EndsWith("-Windows-x64.zip", StringComparison.OrdinalIgnoreCase), "PPSSPPWindows64.exe"),
    };

    public static string Folder(string id) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "XenonLauncher", "Emulators", id);

    /// <summary>The program of an emulator installed here before (null when there is none).</summary>
    public static string? Installed(Choice c)
    {
        var exe = Path.Combine(Folder(c.Id), c.Exe);
        return File.Exists(exe) ? exe : null;
    }

    /// <summary>Downloads and unpacks the newest release. Returns the program's path, or null with the reason.</summary>
    public static async Task<(string? Exe, string? Error)> InstallAsync(Choice c, HttpClient web, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{c.Repo}/releases/latest");
            request.Headers.UserAgent.ParseAdd("XenonLauncher");
            using var response = await web.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return (null, "Não consegui consultar a versão mais nova no GitHub.");
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            string? url = null;
            if (doc.RootElement.TryGetProperty("assets", out var assets))
                foreach (var a in assets.EnumerateArray())
                    if (a.TryGetProperty("name", out var n) && n.GetString() is { } name && c.Asset(name)) { url = a.GetProperty("browser_download_url").GetString(); break; }
            if (url is null || !url.StartsWith("https://github.com/", StringComparison.Ordinal)) return (null, "A versão mais nova não tem o pacote esperado.");

            var folder = Folder(c.Id);
            var temp = folder + ".download";
            Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
            var bytes = await web.GetByteArrayAsync(url, ct);
            if (bytes.Length < 100_000 || bytes.Length > 400_000_000) return (null, "O arquivo baixado não parece certo.");
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
            Directory.CreateDirectory(temp);
            using (var ms = new MemoryStream(bytes))
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Read))
            {
                var root = Path.GetFullPath(temp) + Path.DirectorySeparatorChar;
                long total = 0;
                foreach (var entry in zip.Entries)
                {
                    var dest = Path.GetFullPath(Path.Combine(temp, entry.FullName));
                    if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return (null, "O pacote tem um caminho inválido.");
                    if (entry.Name.Length == 0) { Directory.CreateDirectory(dest); continue; }
                    total += entry.Length;
                    if (total > 1_500_000_000) return (null, "O pacote é grande demais.");
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    entry.ExtractToFile(dest, true);
                }
            }
            // a package with one folder inside: use its content
            var top = Directory.GetDirectories(temp);
            var source = top.Length == 1 && Directory.GetFiles(temp).Length == 0 ? top[0] : temp;
            if (!File.Exists(Path.Combine(source, c.Exe))) { Directory.Delete(temp, true); return (null, "O programa não está no pacote baixado."); }
            if (c.Id == "duckstation") File.WriteAllText(Path.Combine(source, "portable.txt"), "");
            if (c.Id == "ppsspp") Directory.CreateDirectory(Path.Combine(source, "memstick"));
            // keep the player's settings and saves of an earlier copy
            if (Directory.Exists(folder))
                foreach (var keep in new[] { "settings.ini", "memstick", "inis", "savestates", "memcards", "gamesettings", "bios", "covers" })
                {
                    var old = Path.Combine(folder, keep); var fresh = Path.Combine(source, keep);
                    if (Directory.Exists(old) && !Directory.Exists(fresh)) Directory.Move(old, fresh);
                    else if (File.Exists(old) && !File.Exists(fresh)) File.Move(old, fresh);
                }
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Directory.Move(source, folder);
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
            return (Path.Combine(folder, c.Exe), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or InvalidDataException or JsonException or TaskCanceledException)
        {
            return (null, "Não consegui instalar: " + ex.Message);
        }
    }
}
