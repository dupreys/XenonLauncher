using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using XenonLauncher.Core;
using XenonLauncher.Core.Settings;

namespace XenonLauncher.App;

/// <summary>Settings of the desktop mode, in a window in the Windows 11 style.</summary>
public partial class DesktopSettingsWindow : Window
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "XenonLauncher";

    private static AppSettings Cfg => App.Settings;
    private static string DataDir => SettingsStore.DefaultDirectory;
    private static string StoreImageDir => Path.Combine(DataDir, "cache", "store-img");
    private static string HeaderUrlsFile => Path.Combine(DataDir, "cache", "header-urls.json");

    /// <summary>True when something that changes the library list was done (the desktop window then reloads it).</summary>
    public bool LibraryChanged { get; private set; }

    private bool _light = DesktopTheme.IsLight();
    private bool _mica;

    public DesktopSettingsWindow()
    {
        InitializeComponent();
        DesktopTheme.Apply(Resources, _light, false);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _mica = DesktopTheme.ApplyBackdrop(this, _light);
        DesktopTheme.Apply(Resources, _light, _mica);
        DesktopTheme.Changed += OnThemeChanged;
        Closed += (_, _) => DesktopTheme.Changed -= OnThemeChanged;
    }

    private void OnThemeChanged()
    {
        _light = DesktopTheme.IsLight();
        _mica = DesktopTheme.ApplyBackdrop(this, _light);
        DesktopTheme.Apply(Resources, _light, _mica);
    }

    private void OnTheme(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string choice }) return;
        Cfg.DesktopTheme = choice;
        Save();
        DesktopTheme.RaiseChanged();
    }

    private void OnLibraryStyle(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string choice }) return;
        Cfg.DesktopStyle = choice;
        Save();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        StyleDetails.IsChecked = Cfg.DesktopStyle is not ("Hero" or "Steam");
        StyleHero.IsChecked = Cfg.DesktopStyle == "Hero";
        StyleSteam.IsChecked = Cfg.DesktopStyle == "Steam";
        ThemeAuto.IsChecked = Cfg.DesktopTheme is not ("Light" or "Dark");
        ThemeLight.IsChecked = Cfg.DesktopTheme == "Light";
        ThemeDark.IsChecked = Cfg.DesktopTheme == "Dark";
        StartWithWindows.IsChecked = IsStartWithWindows();
        StartInTray.IsChecked = Cfg.StartInTray;
        StartInTray.IsEnabled = StartWithWindows.IsChecked == true;
        TrayOnClose.IsChecked = Cfg.TrayOnClose;
        ShowNotInstalled.IsChecked = Cfg.ShowNotInstalled;
        StartModeCard.Visibility = ModeSwitch.Available ? Visibility.Visible : Visibility.Collapsed;
        ShowStartMode();
        LanguageButton.Content = XenonLauncher.Core.Loc.NameOf(XenonLauncher.Core.Loc.Language);
        ShowScreenMode();
        UpdateSizes();
        CheckUpdates.IsChecked = Cfg.CheckForUpdates;
        AutoDownload.IsChecked = Cfg.AutoUpdate;
        ShowUpdateState();
        var version = typeof(App).Assembly.GetName().Version;
        AboutText.Text = AppTexts.T($"Versão {(version is null ? "" : $"{version.Major}.{version.Minor}.{version.Build}")} · licença MIT · código aberto");
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Close(); e.Handled = true; }
    }

    private static void Save() => App.Store.Save(Cfg);

    // ---- Geral -----------------------------------------------------------------------------------------------------------

    private static bool IsStartWithWindows()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunName) is string;
        }
        catch (Exception) { return false; }
    }

    private static bool SetStartWithWindows(bool on)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (on)
            {
                var exe = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exe)) return false;
                key.SetValue(RunName, $"\"{exe}\" --startup");
            }
            else key.DeleteValue(RunName, false);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException) { return false; }
    }

    private void OnStartWithWindows(object sender, RoutedEventArgs e)
    {
        var on = StartWithWindows.IsChecked == true;
        if (!SetStartWithWindows(on))
        {
            StartWithWindows.IsChecked = !on;
            Message.Text = "Não consegui mudar o início com o Windows.";
            return;
        }
        StartInTray.IsEnabled = on;
        Message.Text = on ? "O XenonLauncher vai abrir junto com o Windows." : "O XenonLauncher não abre mais junto com o Windows.";
    }

    private void OnStartInTray(object sender, RoutedEventArgs e)
    {
        Cfg.StartInTray = StartInTray.IsChecked == true;
        Save();
    }

    private void OnTrayOnClose(object sender, RoutedEventArgs e)
    {
        Cfg.TrayOnClose = TrayOnClose.IsChecked == true;
        Save();
        Message.Text = Cfg.TrayOnClose ? "Ao fechar a janela, o launcher fica na bandeja." : "Ao fechar a janela, o launcher fecha de vez.";
    }

    /// <summary>Set when the language changed: the main window is opened again in the new language.</summary>
    public bool LanguageChanged { get; private set; }

    private void OnLanguage(object sender, RoutedEventArgs e)
    {
        // A small menu under the button with the languages; the current one is checked.
        var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = LanguageButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var (code, name) in XenonLauncher.Core.Loc.Languages)
        {
            var chosen = code;
            var item = new System.Windows.Controls.MenuItem { Header = name, IsCheckable = false, IsChecked = code == XenonLauncher.Core.Loc.Language, FontSize = 14 };
            item.Click += (_, _) =>
            {
                if (chosen == XenonLauncher.Core.Loc.Language) return;
                LanguageChoice.Apply(chosen);
                LanguageChanged = true;
                Close();
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void ShowScreenMode()
    {
        var list = DisplayModes.List();
        ScreenCard.Visibility = list.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        ScreenButton.Content = DisplayModes.Current()?.ToString() ?? "";
    }

    private void OnScreenMode(object sender, RoutedEventArgs e)
    {
        var current = DisplayModes.Current();
        var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = ScreenButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, MaxHeight = 420 };
        foreach (var mode in DisplayModes.List())
        {
            var chosen = mode;
            var item = new System.Windows.Controls.MenuItem { Header = mode.ToString(), IsChecked = mode == current, FontSize = 14 };
            item.Click += (_, _) => ApplyScreenMode(chosen);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    // Tries the mode, then asks for confirmation for 15 seconds; no answer (or Reverter) brings the old mode back.
    private void ApplyScreenMode(DisplayMode mode)
    {
        if (DisplayModes.Current() == mode) return;
        if (!DisplayModes.Try(mode)) { DisplayModes.Revert(); Message.Text = AppTexts.T("O monitor não aceitou essa resolução."); return; }
        var left = 15;
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 16), FontSize = 14 };
        string Line() => $"{mode}\n" + string.Format(AppTexts.T("Voltando à resolução anterior em {0} s se você não confirmar."), left);
        text.Text = Line();
        var keep = new Button { Content = AppTexts.T("Manter"), MinWidth = 96, Height = 32, Margin = new Thickness(0, 0, 8, 0) };
        var back = new Button { Content = AppTexts.T("Reverter"), MinWidth = 96, Height = 32, IsDefault = true, IsCancel = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(keep); buttons.Children.Add(back);
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = AppTexts.T("Manter esta resolução?"), FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
        panel.Children.Add(text); panel.Children.Add(buttons);
        var dialog = new Window
        {
            Title = "XenonLauncher", Content = panel, Width = 420, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true, ShowInTaskbar = false,
        };
        var kept = false;
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => { if (--left <= 0) dialog.Close(); else text.Text = Line(); };
        keep.Click += (_, _) => { kept = true; dialog.Close(); };
        dialog.Closed += (_, _) => timer.Stop();
        timer.Start();
        dialog.ShowDialog();
        if (kept) DisplayModes.Keep(mode); else DisplayModes.Revert();
        ShowScreenMode();
    }

    private void ShowStartMode() => StartModeButton.Content = Cfg.StartMode == "Desktop" ? "Desktop" : "Tela cheia";

    private void OnStartMode(object sender, RoutedEventArgs e)
    {
        Cfg.StartMode = Cfg.StartMode == "Desktop" ? "Fullscreen" : "Desktop";
        Save();
        ShowStartMode();
        Message.Text = "Vale na próxima vez que o XenonLauncher abrir.";
    }

    // ---- Biblioteca ------------------------------------------------------------------------------------------------------

    private void OnShowNotInstalled(object sender, RoutedEventArgs e)
    {
        Cfg.ShowNotInstalled = ShowNotInstalled.IsChecked == true;
        Save();
        LibraryChanged = true;
    }

    private void OnRefresh(object sender, RoutedEventArgs e)
    {
        LibraryChanged = true;
        Close();
    }

    // ---- Armazenamento ---------------------------------------------------------------------------------------------------

    private static long SizeOf(string folder)
    {
        try
        {
            return Directory.Exists(folder) ? new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static string Size(long bytes) =>
        bytes < 1024 * 1024 ? $"{Math.Max(bytes / 1024, 0)} KB" : bytes < 1024L * 1024 * 1024 ? $"{bytes / 1048576.0:0.#} MB" : $"{bytes / 1073741824.0:0.##} GB";

    private void UpdateSizes()
    {
        StoreCacheText.Text = $"Imagens da Loja guardadas no disco: {Size(SizeOf(StoreImageDir))}. Voltam sozinhas quando você abre a Loja no modo tela cheia.";
        ArtCacheText.Text = $"Capas e fundos dos jogos: {Size(SizeOf(LibraryService.ArtCacheDir))}. São baixados de novo ao atualizar a biblioteca.";
    }

    private void OnClearStoreCache(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Directory.Exists(StoreImageDir)) Directory.Delete(StoreImageDir, true);
            if (File.Exists(HeaderUrlsFile)) File.Delete(HeaderUrlsFile);
            Message.Text = "Cache de imagens da Loja limpo.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Message.Text = "Não consegui limpar o cache agora."; }
        UpdateSizes();
    }

    private void OnClearArtCache(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Directory.Exists(LibraryService.ArtCacheDir)) Directory.Delete(LibraryService.ArtCacheDir, true);
            if (Directory.Exists(ImageLoader.ThumbDir)) Directory.Delete(ImageLoader.ThumbDir, true);
            Message.Text = "Capas e fundos apagados. Eles voltam ao atualizar a biblioteca.";
            LibraryChanged = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Message.Text = "Não consegui limpar o cache agora."; }
        UpdateSizes();
    }

    private void OnOpenData(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            Process.Start(new ProcessStartInfo(DataDir) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException) { Message.Text = "Não consegui abrir a pasta."; }
    }
}
