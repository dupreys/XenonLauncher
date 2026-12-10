using System.Diagnostics;
using System.IO;
using System.Windows;
using XenonLauncher.Core;
using XenonLauncher.Core.Settings;

namespace XenonLauncher.App;

/// <summary>
/// In-launcher updates, shared by both modes: looks for a newer GitHub release (at most once a day), downloads the installer
/// (size and SHA-256 are checked), runs it silently and closes the launcher; the installer opens the new version.
/// Also fetches the release notes ("Novidades") to show after an update and from the settings.
/// </summary>
internal static class AppUpdater
{
    /// <summary>"owner/name" of the GitHub repository whose releases are checked.</summary>
    public const string Repository = "dupreys/XenonLauncher";

    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static Version Current => typeof(App).Assembly.GetName().Version ?? new Version(0, 0, 0);

    public static string CurrentText => $"{Math.Max(Current.Major, 0)}.{Math.Max(Current.Minor, 0)}.{Math.Max(Current.Build, 0)}";

    /// <summary>The newer release found (null: up to date or not checked yet).</summary>
    public static UpdateInfo? Available { get; private set; }

    /// <summary>Installer already downloaded and verified (set when AutoUpdate fetched it in the background).</summary>
    public static string? ReadyFile { get; private set; }

    public static bool Busy { get; private set; }

    public static event Action? Changed;

    private static string Folder => Path.Combine(SettingsStore.DefaultDirectory, "update");

    /// <summary>
    /// At start-up: removes the installers an earlier update left behind (about 110 MB each). A file whose name carries a version equal or older
    /// than the running one is useless; one without a version goes when it is more than 3 days old. A newer installer (downloaded, not yet
    /// installed) stays.
    /// </summary>
    public static void CleanOldInstallers()
    {
        _ = Task.Run(() =>
        {
            try
            {
                if (!Directory.Exists(Folder)) return;
                foreach (var file in Directory.EnumerateFiles(Folder))
                {
                    try
                    {
                        var match = System.Text.RegularExpressions.Regex.Match(Path.GetFileName(file), @"\d+\.\d+(\.\d+)?");
                        var old = match.Success && Version.TryParse(match.Value, out var version)
                            ? version <= new Version(Current.Major, Current.Minor, Math.Max(Current.Build, 0))
                            : DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromDays(3);
                        if (old) File.Delete(file);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* in use: next time */ }
                }
                if (!Directory.EnumerateFileSystemEntries(Folder).Any()) Directory.Delete(Folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        });
    }

    /// <summary>Checks GitHub. <paramref name="force"/> ignores the daily limit and the "Verificar atualizações" setting (the Verificar agora button).</summary>
    public static async Task<UpdateInfo?> CheckAsync(bool force)
    {
        var settings = App.Settings;
        if (!force && (!settings.CheckForUpdates || (settings.LastUpdateCheck is { } last && DateTimeOffset.Now - last < TimeSpan.FromHours(20)))) return Available;
        if (!await Gate.WaitAsync(0)) return Available;
        try
        {
            Busy = true; Changed?.Invoke();
            var info = await UpdateChecker.CheckAsync(LibraryService.Web, Repository, Current);
            settings.LastUpdateCheck = DateTimeOffset.Now;
            App.Store.Save(settings);
            if (info is null) { Available = null; if (!force) UpdateInstaller.Clean(Folder); }
            else Available = info;
            return Available;
        }
        finally { Busy = false; Changed?.Invoke(); Gate.Release(); }
    }

    /// <summary>Downloads the installer into %AppData%\XenonLauncher\update (reuses a verified earlier download).</summary>
    public static async Task<bool> DownloadAsync(IProgress<double>? progress)
    {
        if (Available is not { } info || !UpdateInstaller.CanInstall(info)) return false;
        try
        {
            ReadyFile = await UpdateInstaller.DownloadAsync(LibraryService.DownloadHttp, info, Folder, progress);
            Changed?.Invoke();
            return true;
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or IOException or InvalidDataException or TaskCanceledException or UnauthorizedAccessException or InvalidOperationException)
        {
            ReadyFile = null;
            return false;
        }
    }

    /// <summary>Runs the downloaded installer silently and closes the launcher so the installer can replace it.</summary>
    public static bool RunInstaller()
    {
        if (ReadyFile is not { } file || !File.Exists(file)) return false;
        try
        {
            Process.Start(new ProcessStartInfo(file, "/SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS") { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
        Application.Current.Shutdown();
        return true;
    }

    /// <summary>True once after an update: the version running is not the one the user saw last time.</summary>
    public static bool JustUpdated => App.Settings.LastSeenVersion is { Length: > 0 } seen && seen != CurrentText;

    public static void MarkSeen()
    {
        if (App.Settings.LastSeenVersion == CurrentText) return;
        App.Settings.LastSeenVersion = CurrentText;
        App.Store.Save(App.Settings);
    }

    /// <summary>Notes of the running version, as plain text (null when offline or unknown).</summary>
    public static async Task<ReleaseNotesInfo?> NotesAsync() => await ReleaseNotes.FetchAsync(LibraryService.Web, Repository, Current);

    public static string Plain(ReleaseNotesInfo notes) => notes.Body;
}
