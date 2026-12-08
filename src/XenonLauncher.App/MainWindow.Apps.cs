using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using XenonLauncher.Core.Apps;
using XenonLauncher.Core.Epic;

namespace XenonLauncher.App;

// The "Aplicativos" tab: the game stores that are installed on this PC, a few Windows programs (found through the Start menu,
// the same ones as in DeckLauncher) and the programs the user added by hand.
public partial class MainWindow
{
    private sealed class AppEntry
    {
        public string Name { get; init; } = "";
        public string? AppId { get; init; }  // Start menu app: opened through shell:AppsFolder
        public string? Path { get; init; }   // a file: opened directly (also used to read the icon)
        public string? Uri { get; init; }    // a protocol such as ms-settings:
        public string? Url { get; init; }    // a website
        public string Key { get; init; } = "";
    }

    private sealed record BuiltInApp(string Name, string[] Wanted, string? FallbackPath = null, string? FallbackUri = null);

    private static readonly BuiltInApp[] BuiltInApps =
    {
        new("Discord", new[] { "Discord" }),
        new("Explorador de Arquivos", new[] { "Explorador de Arquivos", "File Explorer", "Windows Explorer" },
            FallbackPath: Environment.ExpandEnvironmentVariables(@"%WINDIR%\explorer.exe")),
        new("Microsoft Edge", new[] { "Microsoft Edge" }),
        new("Microsoft Store", new[] { "Microsoft Store", "Loja da Microsoft" }, FallbackUri: "ms-windows-store:"),
        new("Configurações", new[] { "Configurações", "Settings" }, FallbackUri: "ms-settings:"),
        new("AMD Adrenalin", new[] { "AMD Software", "AMD Adrenalin", "Radeon Software" }),
        new("NVIDIA App", new[] { "NVIDIA App" }),
    };

    private IReadOnlyList<StartApp>? _startApps;
    private DateTime _startAppsAt = DateTime.MinValue;
    private bool _startAppsLoading;
    private readonly Dictionary<string, BitmapSource?> _appIcons = new(StringComparer.OrdinalIgnoreCase);
    private List<AppEntry> _appEntries = new();

    /// <summary>Reads the Start menu list (a second or two, off the UI thread) and redraws the tab when it arrives.</summary>
    private async Task LoadStartAppsAsync()
    {
        if (_startAppsLoading) return;
        _startAppsLoading = true;
        try
        {
            var apps = await Task.Run(() => StartApps.ReadAsync());
            if (apps.Count > 0 || _startApps is null) { _startApps = apps; _startAppsAt = DateTime.UtcNow; }
        }
        catch (Exception) { _startApps ??= Array.Empty<StartApp>(); }
        finally { _startAppsLoading = false; }
        if (_page == "Library" && _tab == "Apps") ApplyLibraryView();
    }

    private List<AppEntry> BuildAppEntries()
    {
        var list = new List<AppEntry>();

        // The stores, only when they are installed.
        if (_library.SteamPath is { } steam && Path.GetFullPath(Path.Combine(steam, "steam.exe")) is var steamExe && File.Exists(steamExe))
            list.Add(new AppEntry { Key = "s:Steam", Name = "Steam", Path = steamExe });
        if (EpicProvider.FindLauncherExe() is { } epic) list.Add(new AppEntry { Key = "s:Epic", Name = "Epic Games", Path = Path.GetFullPath(epic) });
        if (LibraryService.GalaxyExe is { } gog) list.Add(new AppEntry { Key = "s:GOG", Name = "GOG Galaxy", Path = Path.GetFullPath(gog) });

        var hidden = App.Settings.HiddenApps;
        foreach (var def in BuiltInApps)
        {
            if (hidden.Contains(def.Name, StringComparer.OrdinalIgnoreCase)) continue;
            var key = "b:" + def.Name;
            var found = _startApps is null ? null : StartApps.Filter(_startApps, def.Wanted).FirstOrDefault();
            if (found is not null) list.Add(new AppEntry { Key = key, Name = def.Name, AppId = found.AppId });
            else if (def.FallbackPath is not null && File.Exists(def.FallbackPath)) list.Add(new AppEntry { Key = key, Name = def.Name, Path = def.FallbackPath });
            else if (def.FallbackUri is not null) list.Add(new AppEntry { Key = key, Name = def.Name, Uri = def.FallbackUri });
        }

        foreach (var manual in App.Settings.ManualApps)
            list.Add(new AppEntry
            {
                Key = "m:" + manual.Key, Name = manual.Name,
                Path = manual.IsWeb ? null : manual.Path, Url = manual.IsWeb ? manual.Url : null,
            });

        var order = AppList.Order(list.Select(e => e.Key), App.Settings.AppsOrder);
        return order.Select(k => list.First(e => e.Key == k)).ToList();
    }

    /// <summary>Draws the tiles of the tab.</summary>
    private void RebuildApps()
    {
        if (_startApps is null || DateTime.UtcNow - _startAppsAt > TimeSpan.FromMinutes(3)) _ = LoadStartAppsAsync();
        _appEntries = BuildAppEntries();
        var sig = string.Join("|", _appEntries.Select(e => e.Key));
        CountText.Text = _appEntries.Count == 1 ? "1 aplicativo" : $"{_appEntries.Count} aplicativos";
        if (sig == (AppsPanel.Tag as string)) return; // same tiles: keep them (and the focus)
        AppsPanel.Tag = sig;
        AppsPanel.Children.Clear();
        foreach (var entry in _appEntries) AppsPanel.Children.Add(CreateAppTile(entry));
    }

    private Button CreateAppTile(AppEntry entry)
    {
        var image = new Image { Margin = new Thickness(56, 36, 56, 60), Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var initial = new TextBlock
        {
            Text = entry.Name.Length > 0 ? entry.Name[..1].ToUpperInvariant() : "?", FontSize = 64, FontWeight = FontWeights.Bold,
            Foreground = (Brush)FindResource("TextSoft"), HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 24),
        };
        var label = new TextBlock
        {
            Text = entry.Name, FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(10, 0, 10, 16), TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var grid = new Grid();
        grid.Children.Add(initial);
        grid.Children.Add(image);
        grid.Children.Add(label);

        var button = new Button { Style = (Style)FindResource("AppTile"), Content = grid, Tag = entry };
        System.Windows.Automation.AutomationProperties.SetName(button, entry.Name);
        button.Click += (_, _) => LaunchApp(entry);
        button.GotKeyboardFocus += (_, _) => { _focused = null; KeepInView(button); };

        var key = entry.Url is not null ? "url:" + entry.Url : entry.AppId is not null ? "app:" + entry.AppId : entry.Path is not null ? "file:" + entry.Path : "uri:" + entry.Uri;
        if (_appIcons.TryGetValue(key, out var cached)) ApplyIcon(cached);
        else _ = LoadIconAsync();
        return button;

        void ApplyIcon(BitmapSource? icon)
        {
            if (icon is null) return;
            image.Source = icon;
            initial.Visibility = Visibility.Collapsed;
        }

        async Task LoadIconAsync()
        {
            var icon = entry.Url is not null ? await LoadSiteIconAsync(entry.Url) : await Task.Run(() => ReadAppIcon(entry));
            _appIcons[key] = icon;
            ApplyIcon(icon);
        }
    }

    private static async Task<BitmapSource?> LoadSiteIconAsync(string url)
    {
        try
        {
            var host = AppList.HostOf(url);
            var bytes = await LibraryService.Web.GetByteArrayAsync($"https://www.google.com/s2/favicons?domain={Uri.EscapeDataString(host)}&sz=128");
            if (bytes.Length == 0) return null;
            using var stream = new MemoryStream(bytes);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception) { return null; }
    }

    /// <summary>The icon Windows shows for the app (runs off the UI thread).</summary>
    private static BitmapSource? ReadAppIcon(AppEntry entry)
    {
        try
        {
            if (entry.AppId is not null && ShellThumbnail.Get(@"shell:AppsFolder\" + entry.AppId, 256, 256, iconOnly: true) is { } icon) return icon;
            if (entry.Path is not null)
            {
                var path = System.IO.Path.GetFullPath(entry.Path); // the registry gives "c:/program files/..." and the shell wants backslashes
                // Windows programs: the icon the shell shows (as it always was). Only the stores' launchers read the big icon stored in the
                // .exe, because the shell gives them a blurry one.
                if (!entry.Key.StartsWith("s:", StringComparison.Ordinal))
                    return ShellThumbnail.Get(path, 256, 256, iconOnly: true);
                BitmapSource? own = null;
                try { own = ReadExeIcon(path); }
                catch (Exception) { }
                if (own is { PixelWidth: >= 128 }) return own;
                return ShellThumbnail.Get(path, 256, 256, iconOnly: true) ?? own;
            }
        }
        catch (Exception) { }
        return null;
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern uint ExtractIconEx(string file, int index, IntPtr[]? large, IntPtr[]? small, uint count);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern uint PrivateExtractIcons(string file, int index, int width, int height, IntPtr[] icons, uint[] ids, uint count, uint flags);

    /// <summary>The icon stored inside an .exe, as big as it gets (256 px when the program has one; the old 32 px one is the last resort).</summary>
    private static BitmapSource? ReadExeIcon(string path)
    {
        foreach (var size in new[] { 256, 128, 64 })
        {
            var handles = new IntPtr[1];
            if (PrivateExtractIcons(path, 0, size, size, handles, new uint[1], 1, 0) == 0 || handles[0] == IntPtr.Zero) continue;
            try
            {
                var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(handles[0], Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                return source;
            }
            finally { DestroyIcon(handles[0]); }
        }
        var large = new IntPtr[1];
        if (ExtractIconEx(path, 0, large, null, 1) == 0 || large[0] == IntPtr.Zero) return null;
        try
        {
            var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(large[0], Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally { DestroyIcon(large[0]); }
    }

    private void LaunchApp(AppEntry entry)
    {
        try
        {
            if (entry.AppId is not null) StartApps.Open(entry.AppId);
            else if (entry.Url is not null) Process.Start(new ProcessStartInfo(entry.Url) { UseShellExecute = true })?.Dispose();
            else if (entry.Uri is not null) Process.Start(new ProcessStartInfo(entry.Uri) { UseShellExecute = true })?.Dispose();
            else if (entry.Path is not null)
            {
                var info = new ProcessStartInfo(entry.Path) { UseShellExecute = true };
                if (Path.GetDirectoryName(entry.Path) is { Length: > 0 } dir && Directory.Exists(dir)) info.WorkingDirectory = dir;
                Process.Start(info)?.Dispose();
            }
            TrackApp(entry);
            Say($"Abrindo {entry.Name}…");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            Say($"Não foi possível abrir {entry.Name}.");
        }
    }
}
