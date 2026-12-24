using System.IO.Compression;
using System.Text.RegularExpressions;

namespace XenonLauncher.Core.Emulation;

/// <summary>
/// Puts the BIOS files a person already owns where each registered emulator looks for them. The person points at ONE folder (loose files, subfolders and .zip
/// files are searched); files are recognised by name and, for the PlayStation, by size (PS1 = 512 KB, PS2 = 4 MB). Nothing in that folder is moved or deleted,
/// and a file that is already in place is left alone. The launcher does not download BIOS files.
/// </summary>
public static class BiosImport
{
    public sealed record Result(int Copied, int Already, List<string> Where);

    private static readonly Regex Ps2Name = new(@"^(scph|ps2-)[\w\-]+\.(bin|rom0|rom1|rom2|erom|mec|nvm)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Ps1Name = new(@"^scph[\w\-]*\.bin$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // names RetroArch cores look for in its system folder (kept in the sub-folder they are in)
    private static readonly string[] RetroNames =
    {
        "scph5501.bin", "scph5500.bin", "scph5502.bin", "scph1001.bin", "scph7001.bin", "scph101.bin",
        "sega_101.bin", "mpr-17933.bin", "saturn_bios.bin", "dc/dc_boot.bin", "dc/dc_flash.bin", "dc_boot.bin", "dc_flash.bin",
        "bios7.bin", "bios9.bin", "firmware.bin", "bios_CD_U.bin", "bios_CD_E.bin", "bios_CD_J.bin", "syscard3.pce", "syscard3.bin",
        "gba_bios.bin", "lynxboot.img", "disksys.rom",
    };

    public static Result Run(string source, IReadOnlyList<EmulatorEntry> emulators)
    {
        var copied = 0; var already = 0; var where = new List<string>();
        var targets = new List<(string Kind, string Folder)>();
        foreach (var e in emulators)
        {
            if (string.IsNullOrWhiteSpace(e.ExePath) || !File.Exists(e.ExePath)) continue;
            var id = Standalone.Identify(e.ExePath)?.Id ?? e.Profile?.ToLowerInvariant();
            var dir = Path.GetDirectoryName(e.ExePath) ?? "";
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (e.Kind == "RetroArch") targets.Add(("retro", BiosCheck.SystemFolder(e.ExePath)));
            else if (id is "duckstation" or "pcsx2")
            {
                var name = id == "pcsx2" ? "PCSX2" : "DuckStation";
                var folder = new[] { Path.Combine(dir, "bios"), Path.Combine(docs, name, "bios") }.FirstOrDefault(Directory.Exists) ?? Path.Combine(dir, "bios");
                targets.Add((id, folder));
            }
        }
        if (targets.Count == 0 || !Directory.Exists(source)) return new(0, 0, where);

        foreach (var (name, size, open) in Candidates(source))
        {
            foreach (var (kind, folder) in targets)
            {
                string? rel = kind switch
                {
                    "retro" => RetroNames.FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase) || string.Equals(Path.GetFileName(n), name, StringComparison.OrdinalIgnoreCase)),
                    "duckstation" => size == 524_288 && Ps1Name.IsMatch(name) ? name : null,
                    "pcsx2" => size >= 1_000_000 && Ps2Name.IsMatch(name) ? name : null,
                    _ => null,
                };
                if (rel is null) continue;
                // RetroArch: "dc_boot.bin" found loose goes to dc\ as well when only the dc\ form is listed
                var dest = Path.Combine(folder, rel.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(dest) && new FileInfo(dest).Length == size) { already++; continue; }
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    using (var input = open()) using (var output = File.Create(dest)) input.CopyTo(output);
                    copied++;
                    if (!where.Contains(folder)) where.Add(folder);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        return new(copied, already, where);
    }

    /// <summary>Every file in the folder (and in the .zip files in it): name, size and a way to open it.</summary>
    private static IEnumerable<(string Name, long Size, Func<Stream> Open)> Candidates(string source)
    {
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(source, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 6 }).Take(20_000).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var file in files)
        {
            if (file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                ZipArchive? zip = null;
                try { zip = ZipFile.OpenRead(file); } catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { }
                if (zip is null) continue;
                using (zip)
                    foreach (var entry in zip.Entries.Where(e => e.Name.Length > 0 && e.Length < 64 * 1024 * 1024).ToList())
                    {
                        var en = entry;
                        yield return (en.Name, en.Length, () => en.Open());
                    }
            }
            else
            {
                var info = new FileInfo(file);
                if (info.Length > 64 * 1024 * 1024) continue;
                var path = file;
                yield return (info.Name, info.Length, () => File.OpenRead(path));
            }
        }
    }
}
