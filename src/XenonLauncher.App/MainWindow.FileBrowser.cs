using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using XenonLauncher.Core;
using XenonLauncher.Core.Manual;

namespace XenonLauncher.App;

// Browser of the computer's folders inside the launcher (drives > folders > .exe), used to add a game outside the stores without the small
// window of the Windows file explorer: it is read with the controller like the rest of the launcher.
public partial class MainWindow
{
    private string? _fbFolder;       // null: the list of drives
    private int _fbToken;            // a slow folder that answers late must not replace the one the person has moved on to
    private const int FbMaxRows = 500;

    private bool FileBrowserOpen => FileBrowser.Visibility == Visibility.Visible;

    private string _fbMode = "game";   // "game": adds a game; "exe": picks a program; "folder": picks a folder
    private string _fbKicker = "Adicionar um jogo";
    private Action<string>? _fbPick;

    private void OpenFileBrowser() => OpenPicker("game", "Adicionar um jogo", null, null);

    /// <summary>Opens the browser to pick a program ("exe") or a folder ("folder"); <paramref name="onPick"/> gets the path. <paramref name="start"/>: the folder to show first.</summary>
    private void OpenPicker(string mode, string kicker, string? start, Action<string>? onPick)
    {
        _fbMode = mode;
        _fbKicker = kicker;
        _fbPick = onPick;
        FileBrowser.Visibility = Visibility.Visible;
        _ = ShowFolderAsync(start is not null && Directory.Exists(start) ? start : null, null);
    }

    private void CloseFileBrowser()
    {
        _fbToken++;
        FileBrowser.Visibility = Visibility.Collapsed;
        FbRows.Children.Clear();
        if (_fbMode is "game" or "drive") FocusContent();
        else Dispatcher.BeginInvoke(new Action(() => FocusRow(_rowIndex)), System.Windows.Threading.DispatcherPriority.Loaded); // back to the Settings row that opened it
    }

    /// <summary>B: one folder up; from the top of a drive to the list of drives; from the list of drives it closes.</summary>
    private void FileBrowserUp()
    {
        Sfx.Play("back");
        if (_fbFolder is null) { CloseFileBrowser(); return; }
        if (IsSpecial(_fbFolder)) { _ = ShowFolderAsync(null, _fbFolder); return; }
        var parent = Directory.GetParent(Path.TrimEndingDirectorySeparator(_fbFolder))?.FullName;
        _ = ShowFolderAsync(parent, _fbFolder);
    }

    /// <summary>Moves the selection inside the list only: it stops at the first and at the last row, so the focus never leaves this window for the screen behind it.</summary>
    private void FileBrowserMove(int step)
    {
        var rows = FbRows.Children.OfType<Button>().ToList();
        if (rows.Count == 0) return;
        var now = rows.FindIndex(b => b.IsKeyboardFocused || b.IsKeyboardFocusWithin);
        var next = Math.Clamp((now < 0 ? 0 : now) + step, 0, rows.Count - 1);
        if (next == now) return;
        rows[next].Focus();
        rows[next].BringIntoView();
        Sfx.Play("move");
    }

    private sealed record FbEntry(string Kind, string Label, string Detail, string Path, string Glyph);

    private async Task ShowFolderAsync(string? folder, string? cameFrom)
    {
        var token = ++_fbToken;
        _fbFolder = folder;
        FbKicker.Text = AppTexts.T(_fbKicker);
        FbTitle.Text = folder is null ? AppTexts.T("Este dispositivo") : IsSpecial(folder) ? AppTexts.T(folder == SteamToken ? "Atalhos da Steam" : "Encontrados no computador") : (Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)) is { Length: > 0 } leaf ? leaf : folder);
        FbPath.Text = folder is not null && IsSpecial(folder) ? "" : folder ?? AppTexts.T(_fbMode == "drive" ? "Escolha o disco" : _fbMode == "game" ? "Escolha o disco ou a pasta onde está o jogo" : _fbMode == "exe" ? "Escolha o disco ou a pasta onde está o programa" : "Escolha o disco e a pasta");
        FbHint.Text = AppTexts.T(_fbMode == "game" ? "A  Abrir / adicionar     B  Voltar" : "A  Abrir / escolher     B  Voltar");

        List<FbEntry> entries;
        string? problem = null;
        var mode = _fbMode;
        try { entries = await Task.Run(() => ReadFolder(folder, mode)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            entries = new List<FbEntry>();
            problem = ex.Message;
        }
        if (token != _fbToken) return;

        FbRows.Children.Clear();
        Button? focus = null;
        if (folder is not null && _fbMode == "folder") FbRows.Children.Add(MakeFbRow(new FbEntry("here", AppTexts.T("Usar esta pasta"), folder, folder, "\uE73E"), ref focus, null));
        if (folder is null && _fbMode == "game") FbRows.Children.Add(MakeFbRow(new FbEntry("dialog", AppTexts.T("Procurar no Explorador de Arquivos..."), AppTexts.T("Abre a janela do Windows para escolher o .exe"), "", ""), ref focus, null));
        foreach (var entry in entries) FbRows.Children.Add(MakeFbRow(entry, ref focus, cameFrom));
        if (problem is not null)
            FbRows.Children.Add(new TextBlock { Text = AppTexts.T("Não consegui abrir esta pasta.") + " " + problem, FontSize = 20, Foreground = (Brush)FindResource("TextMuted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 14, 8, 0) });
        else if (entries.Count == 0)
            FbRows.Children.Add(new TextBlock { Text = AppTexts.T("Nada para adicionar aqui."), FontSize = 22, Foreground = (Brush)FindResource("TextMuted"), Margin = new Thickness(8, 14, 8, 0) });
        FbScroll.ScrollToTop();
        var target = focus ?? FbRows.Children.OfType<Button>().FirstOrDefault();
        if (target is not null) Dispatcher.BeginInvoke(new Action(() => { target.Focus(); target.BringIntoView(); }), System.Windows.Threading.DispatcherPriority.Loaded);
        else Dispatcher.BeginInvoke(new Action(() => FileBrowser.Focus()), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private const string SteamToken = "special:steam";
    private const string FoundToken = "special:found";

    private static bool IsSpecial(string? folder) => folder is SteamToken or FoundToken;

    private static bool WantedProgram(string name) =>
        name.StartsWith("ES-DE", StringComparison.OrdinalIgnoreCase) || name.StartsWith("EmulationStation", StringComparison.OrdinalIgnoreCase) || name.StartsWith("retroarch", StringComparison.OrdinalIgnoreCase);

    private static List<FbEntry> ReadFolder(string? folder, string mode)
    {
        var list = new List<FbEntry>();
        if (folder == SteamToken) return SteamShortcuts();
        if (folder == FoundToken) return FindPrograms();
        if (folder is null)
        {
            var drives = new List<string>();
            foreach (var drive in DriveInfo.GetDrives())
            {
                string label;
                try { if (!drive.IsReady) continue; label = drive.VolumeLabel; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
                if (mode == "drive")
                {
                    string free;
                    try { free = FormatFree(drive.AvailableFreeSpace); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { free = ""; }
                    list.Add(new FbEntry("drive", drive.Name.TrimEnd('\\'), (label.Length > 0 ? label + "  ·  " : "") + free, drive.Name.Substring(0, 1), "\uEDA2"));
                    continue;
                }
                list.Add(new FbEntry("folder", drive.Name.TrimEnd('\\'), label, drive.RootDirectory.FullName, "\uEDA2"));
                drives.Add(drive.RootDirectory.FullName);
            }
            if (mode == "drive") return list;
            // quick ways in: the folders that are hidden or deep, where programs like EmuDeck keep theirs
            var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (Directory.Exists(roaming)) list.Add(new FbEntry("folder", AppTexts.T("Dados de aplicativos (AppData)"), roaming, roaming, "\uE80F"));
            foreach (var root in drives)
            {
                var emulation = Path.Combine(root, "Emulation");
                if (Directory.Exists(emulation)) list.Add(new FbEntry("folder", "Emulation", emulation, emulation, "\uE8B7"));
            }
            if (mode == "exe")
            {
                list.Add(new FbEntry("folder", AppTexts.T("Encontrados no computador"), AppTexts.T("Procura o ES-DE e o RetroArch (EmuDeck e instalações comuns)"), FoundToken, "\uE721"));
                if (SteamShortcuts().Count > 0) list.Add(new FbEntry("folder", AppTexts.T("Atalhos da Steam"), AppTexts.T("Programas que você adicionou à Steam"), SteamToken, "\uE7FC"));
            }
            return list;
        }

        // folders first, then files; what Windows marks as hidden still shows (AppData is hidden) but after the others
        var visibleDirs = new List<FbEntry>();
        var hiddenDirs = new List<FbEntry>();
        foreach (var dir in Directory.EnumerateDirectories(folder).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            FileAttributes attributes;
            try { attributes = File.GetAttributes(dir); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            if ((attributes & FileAttributes.System) != 0) continue;
            var hidden = (attributes & FileAttributes.Hidden) != 0;
            (hidden ? hiddenDirs : visibleDirs).Add(new FbEntry("folder", Path.GetFileName(dir), hidden ? AppTexts.T("Pasta oculta") : "", dir, "\uE8B7"));
        }
        list.AddRange(visibleDirs);
        list.AddRange(hiddenDirs);
        if (list.Count > FbMaxRows) list.RemoveRange(FbMaxRows, list.Count - FbMaxRows);
        if (mode == "folder" || list.Count >= FbMaxRows) return list; // only folders

        foreach (var file in Directory.EnumerateFiles(folder, "*.exe").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            try { if ((File.GetAttributes(file) & FileAttributes.System) != 0) continue; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            string? product = null;
            try { product = FileVersionInfo.GetVersionInfo(file).ProductName; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
            var name = string.IsNullOrWhiteSpace(product) ? Path.GetFileNameWithoutExtension(file) : product.Trim();
            list.Add(new FbEntry("exe", Path.GetFileName(file), name, file, "\uE7FC"));
            if (list.Count >= FbMaxRows) break;
        }
        return list;
    }

    private static string FormatFree(long bytes) => AppTexts.T("livres:") + " " + (bytes >= 1L << 40 ? $"{bytes / (double)(1L << 40):0.#} TB" : $"{bytes / (double)(1L << 30):0} GB");

    /// <summary>ES-DE and RetroArch in the places EmuDeck and the installers use (AppData\Roaming\EmuDeck, Emulation\tools, Program Files...).</summary>
    private static List<FbEntry> FindPrograms()
    {
        var roots = new List<string>();
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        roots.Add(Path.Combine(roaming, "EmuDeck"));
        roots.Add(Path.Combine(roaming, "RetroArch"));
        roots.Add(Path.Combine(local, "Programs"));
        roots.Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        roots.Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "ES-DE"));
        foreach (var drive in DriveInfo.GetDrives())
        {
            try { if (!drive.IsReady) continue; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            roots.Add(Path.Combine(drive.RootDirectory.FullName, "Emulation", "tools"));
            roots.Add(Path.Combine(drive.RootDirectory.FullName, "Emulation", "emulators"));
            roots.Add(Path.Combine(drive.RootDirectory.FullName, "Emulation"));
        }
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<FbEntry>();
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root) || list.Count >= 30) continue;
            try
            {
                foreach (var file in Directory.EnumerateFiles(root, "*.exe", options))
                {
                    if (!WantedProgram(Path.GetFileName(file)) || !seen.Add(file)) continue;
                    list.Add(new FbEntry("exe", Path.GetFileName(file), file, file, "\uE7FC"));
                    if (list.Count >= 30) break;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return list;
    }

    private static readonly Regex SteamField = new("\u0001(?:(?<k>AppName)|(?<k>[Ee]xe))\u0000(?<v>[^\u0000]*)\u0000", RegexOptions.Compiled);

    /// <summary>The programs the person added to Steam as "non-Steam games" (userdata\id\config\shortcuts.vdf), when the program still exists.</summary>
    private static List<FbEntry> SteamShortcuts()
    {
        var list = new List<FbEntry>();
        try
        {
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is not string steam) return list;
            var users = Path.Combine(steam, "userdata");
            if (!Directory.Exists(users)) return list;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var user in Directory.EnumerateDirectories(users))
            {
                var file = Path.Combine(user, "config", "shortcuts.vdf");
                if (!File.Exists(file)) continue;
                var text = System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(file));
                string? name = null;
                foreach (Match m in SteamField.Matches(text))
                {
                    var value = m.Groups["v"].Value;
                    if (m.Groups["k"].Value == "AppName") { name = value; continue; }
                    var exe = value.Trim().Trim('"');
                    if (exe.Length > 0 && File.Exists(exe) && seen.Add(exe)) list.Add(new FbEntry("exe", string.IsNullOrWhiteSpace(name) ? Path.GetFileName(exe) : name, exe, exe, "\uE7FC"));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return list;
    }

    private Button MakeFbRow(FbEntry entry, ref Button? focus, string? cameFrom)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(new TextBlock { Text = entry.Glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 28, Foreground = (Brush)FindResource("TextSoft"), VerticalAlignment = VerticalAlignment.Center });
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(new TextBlock { Text = entry.Label, FontSize = 26, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        if (entry.Detail.Length > 0)
        {
            var detail = entry.Kind == "exe" && _fbMode == "game" ? AppTexts.T("Adicionar como") + " \"" + entry.Detail + "\"" : entry.Detail;
            texts.Children.Add(new TextBlock { Text = detail, FontSize = 19, Foreground = (Brush)FindResource("TextMuted"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0) });
        }
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);
        var button = new Button { Style = (Style)FindResource("SettingRow"), Content = grid };
        button.GotKeyboardFocus += (_, _) => button.BringIntoView();
        button.Click += (_, _) => OnFbPick(entry);
        if (cameFrom is not null && string.Equals(entry.Path.TrimEnd('\\'), cameFrom.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) focus = button; // coming back: the folder we left stays selected
        return button;
    }

    private void OnFbPick(FbEntry entry)
    {
        switch (entry.Kind)
        {
            case "folder": _ = ShowFolderAsync(entry.Path, null); break;
            case "drive":
                var chosen = _fbPick;
                CloseFileBrowser();
                chosen?.Invoke(entry.Path);
                break;
            case "dialog": CloseFileBrowser(); AddGameWithDialog(); break;
            case "here" or "exe" when _fbMode != "game":
                var pick = _fbPick;
                CloseFileBrowser();
                pick?.Invoke(entry.Path);
                break;
            case "exe":
                var game = ManualProvider.Add(App.Settings.ManualGames, entry.Path, "");
                CloseFileBrowser();
                if (game is null) { Say("Esse jogo já está na lista, ou o arquivo não é um .exe válido."); return; }
                App.Store.Save(App.Settings);
                Say($"{game.Name} adicionado.");
                _ = RefreshAsync();
                break;
        }
    }
}
