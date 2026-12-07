using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace XenonLauncher.Core.Epic;

/// <summary>
/// Wrapper around Legendary (github.com/legendary-gl/legendary, GPL-3.0), an open-source Epic Games client run as a separate program.
/// The launcher signs in with it and installs Epic games straight from Epic's servers (like the GOG downloader), so the progress,
/// the time left, pause and cancel are the real ones and no window of the Epic launcher is involved.
/// </summary>
public static class Legendary
{
    private const string Version = "0.21.1";
    private const string Sha256X64 = "6be77857dc0a6dd33ea7442ce8b5291944ec6da53757f81ca95b57ce794baf5b";
    private const string Sha256Arm = "5ca178d75713cb92ee24daa5df1905c75f05b8b403383669ca7aa32a5809fba3";

    private static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XenonLauncher");
    private static string ToolsDir => Path.Combine(Root, "tools");

    /// <summary>Legendary's own settings folder (sign-in, installed.json, resume data): kept apart from any other Legendary on the PC.</summary>
    public static string ConfigDir => Path.Combine(Root, "legendary");

    public static string Exe => Path.Combine(ToolsDir, $"legendary-{Version}.exe");
    public static bool IsDownloaded => File.Exists(Exe);

    /// <summary>Where the games go: Games\Epic in the user's folder.</summary>
    public static string InstallBase => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Games", "Epic");

    /// <summary>True when the Epic Games Launcher on this PC remembers a sign-in that can be taken over.</summary>
    public static bool LauncherSignInFound
    {
        get
        {
            try
            {
                var ini = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"EpicGamesLauncher\Saved\Config\Windows\GameUserSettings.ini");
                if (!File.Exists(ini)) return false;
                var remember = false;
                foreach (var raw in File.ReadLines(ini))
                {
                    var line = raw.Trim();
                    if (line.StartsWith('[')) remember = line.Equals("[RememberMe]", StringComparison.OrdinalIgnoreCase);
                    else if (remember && line.StartsWith("Data=", StringComparison.OrdinalIgnoreCase) && line.Length > 20) return true;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }

    private static readonly SemaphoreSlim DownloadLock = new(1, 1);

    /// <summary>Downloads Legendary (once) and checks it against the known hash before it is ever run.</summary>
    public static async Task EnsureInstalledAsync(CancellationToken ct = default)
    {
        if (File.Exists(Exe)) return;
        await DownloadLock.WaitAsync(ct);
        try
        {
            if (File.Exists(Exe)) return;
            Directory.CreateDirectory(ToolsDir);
            var arm = RuntimeInformation.OSArchitecture == Architecture.Arm64;
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("XenonLauncher/1.3");
            var bytes = await http.GetByteArrayAsync($"https://github.com/legendary-gl/legendary/releases/download/{Version}/legendary_windows_{(arm ? "arm64" : "x64")}.exe", ct);
            if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(arm ? Sha256Arm : Sha256X64, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("O download do Legendary não pôde ser verificado.");
            await File.WriteAllBytesAsync(Exe + ".tmp", bytes, ct);
            File.Move(Exe + ".tmp", Exe, overwrite: true);
        }
        finally { DownloadLock.Release(); }
    }

    private static ProcessStartInfo Start(string args)
    {
        var psi = new ProcessStartInfo(Exe, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["LEGENDARY_CONFIG_PATH"] = ConfigDir;
        return psi;
    }

    /// <summary>Runs Legendary; every output line goes to <paramref name="onLine"/>. Cancelling kills it (and its children).</summary>
    public static async Task<(int Code, string Output)> RunAsync(string args, CancellationToken ct = default, Action<string>? onLine = null)
    {
        await EnsureInstalledAsync(ct);
        Directory.CreateDirectory(ConfigDir);
        using var p = new Process { StartInfo = Start(args) };
        var all = new StringBuilder();
        var last = new StringBuilder();
        void Line(string? l)
        {
            if (l is null) return;
            lock (all) { all.AppendLine(l); last.Clear().Append(l); }
            onLine?.Invoke(l);
        }
        p.OutputDataReceived += (_, e) => Line(e.Data);
        p.ErrorDataReceived += (_, e) => Line(e.Data);
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        using (ct.Register(() => { try { p.Kill(entireProcessTree: true); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { } }))
            await p.WaitForExitAsync(CancellationToken.None);
        ct.ThrowIfCancellationRequested();
        return (p.ExitCode, all.ToString());
    }

    public static async Task<bool> IsSignedInAsync(CancellationToken ct = default)
    {
        if (!IsDownloaded) return false;
        var (code, output) = await RunAsync("status --json", ct);
        if (code != 0) return false;
        try
        {
            var json = output[output.IndexOf('{')..];
            using var doc = JsonDocument.Parse(json);
            var account = doc.RootElement.GetProperty("account").GetString();
            return !string.IsNullOrEmpty(account) && !account.Contains("not logged in", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or ArgumentOutOfRangeException) { return false; }
    }

    /// <summary>Takes over the sign-in of the Epic Games Launcher on this PC.</summary>
    public static async Task<bool> TryImportLauncherLoginAsync(CancellationToken ct = default)
    {
        var (code, _) = await RunAsync("-y auth --import", ct);
        return code == 0 && await IsSignedInAsync(ct);
    }

    /// <summary>Signs in with the one-time code Epic's login page gives.</summary>
    public static async Task<bool> SignInWithCodeAsync(string authorizationCode, CancellationToken ct = default)
    {
        if (!Regex.IsMatch(authorizationCode, @"\A[A-Za-z0-9_-]{16,512}\z")) return false;
        var (code, _) = await RunAsync($"auth --code {authorizationCode}", ct);
        return code == 0 && await IsSignedInAsync(ct);
    }

    // ---- Install ---------------------------------------------------------------------------------------------------------

    /// <summary>What Legendary reports while it downloads. Zero values mean "not known yet".</summary>
    public sealed record InstallProgress(double Fraction, long TotalBytes, long DoneBytes, double BytesPerSecond, double EtaSeconds, bool Installing);

    private static readonly Regex ProgressRx = new(@"Progress:\s*(?<p>[\d.,]+)%(?:.*?ETA:\s*(?<h>\d+):(?<m>\d+):(?<s>\d+))?", RegexOptions.CultureInvariant);
    private static readonly Regex SpeedRx = new(@"Download\s*-\s*(?<v>[\d.,]+)\s*(?<u>[KMGT]?i?B)/s", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex SizeRx = new(@"Download size:\s*(?<v>[\d.,]+)\s*(?<u>[KMGT]?i?B)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex DownloadedRx = new(@"Downloaded:\s*(?<v>[\d.,]+)\s*(?<u>[KMGT]?i?B)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>Keeps what the output lines say; feed it every line, read <see cref="Current"/> after each.</summary>
    public sealed class ProgressParser
    {
        private long _total, _downloaded;
        private double _fraction, _speed, _eta;
        private bool _installing;

        public InstallProgress Current => new(_fraction, _total, _fraction > 0 && _total > 0 ? (long)(_fraction * _total) : _downloaded, _speed, _eta, _installing);

        /// <summary>True when the line changed something worth showing.</summary>
        public bool Feed(string line)
        {
            Match m;
            if ((m = ProgressRx.Match(line)).Success)
            {
                _fraction = Math.Clamp(Num(m.Groups["p"].Value) / 100, 0, 1);
                if (m.Groups["h"].Success)
                    _eta = int.Parse(m.Groups["h"].Value) * 3600 + int.Parse(m.Groups["m"].Value) * 60 + int.Parse(m.Groups["s"].Value);
                return true;
            }
            if ((m = SpeedRx.Match(line)).Success) { _speed = ToBytes(m.Groups["v"].Value, m.Groups["u"].Value); return true; }
            if ((m = SizeRx.Match(line)).Success) { _total = (long)ToBytes(m.Groups["v"].Value, m.Groups["u"].Value); return true; }
            if ((m = DownloadedRx.Match(line)).Success) { _downloaded = (long)ToBytes(m.Groups["v"].Value, m.Groups["u"].Value); return true; }
            if (line.Contains("Finished download", StringComparison.OrdinalIgnoreCase) || line.Contains("prerequisite", StringComparison.OrdinalIgnoreCase)) { _installing = true; return true; }
            return false;
        }
    }

    private static double Num(string s) => double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;

    private static double ToBytes(string value, string unit)
    {
        var factor = char.ToUpperInvariant(unit[0]) switch
        {
            'K' => 1024d, 'M' => 1024d * 1024, 'G' => 1024d * 1024 * 1024, 'T' => 1024d * 1024 * 1024 * 1024, _ => 1d,
        };
        return Num(value) * factor;
    }

    /// <summary>
    /// Installs (or resumes) a game into <paramref name="basePath"/>. Throws InvalidOperationException with Legendary's last line
    /// when it fails, OperationCanceledException when cancelled (pause = cancel; running it again resumes where it stopped).
    /// </summary>
    public static async Task InstallAsync(string appName, string basePath, Action<InstallProgress> report, CancellationToken ct)
    {
        Directory.CreateDirectory(basePath);
        var parser = new ProgressParser();
        string lastLine = "";
        var (code, _) = await RunAsync($"-y install {appName} --base-path \"{basePath}\" --skip-sdl", ct, line =>
        {
            if (!string.IsNullOrWhiteSpace(line)) lastLine = line.Trim();
            if (parser.Feed(line)) report(parser.Current);
        });
        if (code != 0) throw new InvalidOperationException(string.IsNullOrEmpty(lastLine) ? $"Legendary terminou com o código {code}." : lastLine);
    }

    /// <summary>Updates an installed game to the newest build (Legendary only downloads what changed). Same errors and pause behaviour as <see cref="InstallAsync"/>.</summary>
    public static async Task UpdateAsync(string appName, Action<InstallProgress> report, CancellationToken ct)
    {
        var parser = new ProgressParser();
        string lastLine = "";
        var (code, _) = await RunAsync($"-y update {appName} --skip-sdl", ct, line =>
        {
            if (!string.IsNullOrWhiteSpace(line)) lastLine = line.Trim();
            if (parser.Feed(line)) report(parser.Current);
        });
        if (code != 0) throw new InvalidOperationException(string.IsNullOrEmpty(lastLine) ? $"Legendary terminou com o código {code}." : lastLine);
    }

    /// <summary>
    /// The installed games that have a newer build on Epic: "legendary list --json" lists every owned game with its newest build
    /// (asset_infos.Windows.build_version); it is compared with the version Legendary saved when it installed the game.
    /// Best effort: an unreadable answer means "no updates found".
    /// </summary>
    public static async Task<IReadOnlyList<string>> GamesWithUpdateAsync(CancellationToken ct = default)
    {
        var installed = InstalledGames();
        if (installed.Count == 0) return Array.Empty<string>();
        var (code, output) = await RunAsync("list --json", ct);
        if (code != 0) return Array.Empty<string>();
        return FindUpdates(installed, output);
    }

    /// <summary>Pure part of <see cref="GamesWithUpdateAsync"/>: compares versions in Legendary's JSON with the installed ones.</summary>
    public static IReadOnlyList<string> FindUpdates(IReadOnlyList<InstalledGame> installed, string json)
    {
        var result = new List<string>();
        try
        {
            var start = json.IndexOf('[');
            if (start < 0) return result;
            using var doc = JsonDocument.Parse(json[start..]);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return result;
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("app_name", out var nameEl) || nameEl.GetString() is not { } name) continue;
                var local = installed.FirstOrDefault(g => string.Equals(g.AppName, name, StringComparison.OrdinalIgnoreCase));
                if (local?.Version is not { Length: > 0 } have) continue;
                if (!item.TryGetProperty("asset_infos", out var infos) || infos.ValueKind != JsonValueKind.Object
                    || !infos.TryGetProperty("Windows", out var win) || win.ValueKind != JsonValueKind.Object
                    || !win.TryGetProperty("build_version", out var ver) || ver.ValueKind != JsonValueKind.String) continue;
                var remote = ver.GetString();
                if (!string.IsNullOrEmpty(remote) && !string.Equals(remote, have, StringComparison.Ordinal)) result.Add(local.AppName);
            }
        }
        catch (JsonException) { }
        return result;
    }

    public static async Task<bool> UninstallAsync(string appName, CancellationToken ct = default)
    {
        var (code, _) = await RunAsync($"-y uninstall {appName}", ct);
        return code == 0;
    }

    // ---- Installed games ----------------------------------------------------------------------------------------------------

    public sealed record InstalledGame(string AppName, string Title, string Path, string? Version, string? Executable);

    /// <summary>The games Legendary installed (its installed.json); entries whose folder is gone are skipped.</summary>
    public static IReadOnlyList<InstalledGame> InstalledGames()
    {
        var list = new List<InstalledGame>();
        var file = Path.Combine(ConfigDir, "installed.json");
        if (!File.Exists(file)) return list;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var entry in doc.RootElement.EnumerateObject())
            {
                var item = entry.Value;
                string? S(string n) => item.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                if (item.TryGetProperty("is_dlc", out var dlc) && dlc.ValueKind == JsonValueKind.True) continue;
                if (S("install_path") is not { Length: > 0 } folder || !Directory.Exists(folder) || S("title") is not { Length: > 0 } title) continue;
                list.Add(new InstalledGame(entry.Name, title, folder, S("version"), S("executable")));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return list;
    }

    public static bool IsInstalledByLegendary(string appName) =>
        InstalledGames().Any(g => string.Equals(g.AppName, appName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Starts a game installed by Legendary (it checks the account's ownership first).</summary>
    public static void Launch(string appName, string? extraArgs = null)
    {
        var psi = new ProcessStartInfo(Exe, $"launch {appName}" + (string.IsNullOrWhiteSpace(extraArgs) ? "" : " " + extraArgs.Trim()))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.Environment["LEGENDARY_CONFIG_PATH"] = ConfigDir;
        Process.Start(psi)?.Dispose();
    }
}
