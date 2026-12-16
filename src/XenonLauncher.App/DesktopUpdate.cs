using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using XenonLauncher.Core;

namespace XenonLauncher.App;

// Desktop mode: the Atualização card in the settings window, the startup check and the "Novidades" window.
public partial class DesktopSettingsWindow
{
    private void ShowUpdateState()
    {
        UpdateText.Text = AppTexts.T(AppUpdater.ReadyFile is not null ? "Atualização baixada: pronta para instalar."
            : AppUpdater.Available is { } a ? "Versão " + a.Version.ToString(3) + " disponível."
            : "XenonLauncher " + AppUpdater.CurrentText + " · em dia.");
        UpdateNowButton.Content = AppTexts.T(AppUpdater.ReadyFile is not null ? "Instalar agora" : AppUpdater.Available is not null ? "Baixar e instalar" : "Verificar agora");
    }

    private void OnUpdateOptions(object sender, RoutedEventArgs e)
    {
        Cfg.CheckForUpdates = CheckUpdates.IsChecked == true;
        Cfg.AutoUpdate = AutoDownload.IsChecked == true;
        App.Store.Save(Cfg);
    }

    private async void OnUpdateNow(object sender, RoutedEventArgs e)
    {
        if (AppUpdater.Busy) return;
        UpdateNowButton.IsEnabled = false;
        try
        {
            if (AppUpdater.ReadyFile is null)
            {
                if (AppUpdater.Available is null)
                {
                    UpdateText.Text = AppTexts.T("Procurando atualização…");
                    if (await AppUpdater.CheckAsync(true) is null) { ShowUpdateState(); UpdateText.Text = AppTexts.T("O XenonLauncher já está na versão mais recente."); return; }
                }
                if (AppUpdater.Available is { } info && !UpdateInstaller.CanInstall(info)) { UpdateText.Text = AppTexts.T("Essa versão não tem instalador verificável. Baixe pela página da release."); return; }
                var progress = new Progress<double>(p => UpdateText.Text = AppTexts.T("Baixando a atualização…") + $" {(int)(p * 100)}%");
                if (!await AppUpdater.DownloadAsync(progress)) { UpdateText.Text = AppTexts.T("O download da atualização falhou. Tente de novo."); return; }
            }
            if ((Owner as DesktopWindow)?.HasRunningGames == true) { UpdateText.Text = AppTexts.T("Feche o jogo aberto para instalar a atualização. Ela já está baixada."); return; }
            UpdateText.Text = AppTexts.T("Instalando a atualização. O XenonLauncher vai reabrir sozinho.");
            if (!AppUpdater.RunInstaller()) UpdateText.Text = AppTexts.T("Não consegui iniciar o instalador.");
        }
        finally { UpdateNowButton.IsEnabled = true; }
    }

    private async void OnShowNotes(object sender, RoutedEventArgs e)
    {
        UpdateText.Text = AppTexts.T("Carregando as novidades…");
        var notes = await AppUpdater.NotesAsync();
        ShowUpdateState();
        if (notes is null) { UpdateText.Text = AppTexts.T("Não consegui carregar as novidades agora."); return; }
        ReleaseNotesWindow.Show(this, notes);
    }
}

internal static class ReleaseNotesWindow
{
    public static void Show(Window owner, ReleaseNotesInfo notes)
    {
        var light = DesktopTheme.IsLight();
        var window = new Window
        {
            Title = AppTexts.T("Novidades") + " · " + notes.Tag, Owner = owner, Width = 620, Height = 560, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false, FontSize = 14, FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
            Background = new SolidColorBrush(light ? Color.FromRgb(0xF3, 0xF3, 0xF3) : Color.FromRgb(0x20, 0x20, 0x20)),
            Foreground = new SolidColorBrush(light ? Colors.Black : Colors.White),
        };
        var grid = new Grid { Margin = new Thickness(20) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(new TextBlock { Text = notes.Title, FontSize = 22, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        var body = new TextBlock { Text = notes.Body, TextWrapping = TextWrapping.Wrap, LineHeight = 21 };
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(scroll, 1); grid.Children.Add(scroll);
        var close = new Button { Content = AppTexts.T("Fechar"), MinWidth = 100, Height = 32, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), IsDefault = true, IsCancel = true };
        Grid.SetRow(close, 2); grid.Children.Add(close);
        window.Content = grid;
        window.ShowDialog();
    }
}

public partial class DesktopWindow
{
    private bool _updateNoted;

    /// <summary>On start: show the notes once after an update, then look for a newer version (at most once a day).</summary>
    private async Task StartUpdateWatchAsync()
    {
        try
        {
            var justUpdated = AppUpdater.JustUpdated;
            AppUpdater.MarkSeen(); // the notes come once: marked before the window opens
            if (await AppUpdater.AutoUpdateAsync(() => _runs.Count > 0, text => StatusText.Text = text)) return; // installing: the launcher is closing
            if (justUpdated && await AppUpdater.NotesAsync() is { } notes) ReleaseNotesWindow.Show(this, notes);
            var info = await AppUpdater.CheckAsync(false);
            if (info is null || _updateNoted) return;
            _updateNoted = true;
            var ready = AppUpdater.ReadyFile is not null;
            var ask = AppTexts.T(ready ? "A versão {0} foi baixada. Instalar agora? O XenonLauncher fecha e reabre sozinho." : "A versão {0} do XenonLauncher está disponível. Baixar e instalar agora?");
            if (MessageBox.Show(this, string.Format(ask, info.Version.ToString(3)), "XenonLauncher", MessageBoxButton.YesNo, MessageBoxImage.Information) != MessageBoxResult.Yes) { StatusText.Text = AppTexts.T("Atualização disponível") + " · " + AppTexts.T("Configurações > Atualização"); return; }
            StatusText.Text = AppTexts.T("Baixando a atualização…");
            if (!ready && !await AppUpdater.DownloadAsync(new Progress<double>(p => StatusText.Text = AppTexts.T("Baixando a atualização…") + $" {(int)(p * 100)}%")))
                { StatusText.Text = AppTexts.T("O download da atualização falhou. Tente de novo."); return; }
            if (_runs.Count > 0) { StatusText.Text = AppTexts.T("Feche o jogo aberto para instalar a atualização. Ela já está baixada."); return; }
            AppUpdater.RunInstaller();
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or InvalidOperationException) { }
    }
}
