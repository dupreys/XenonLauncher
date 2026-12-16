using System.IO;
using System.Windows;
using XenonLauncher.Core.Manual;

namespace XenonLauncher.App;

// The "Adicionados" tab: games outside the stores, added by choosing their .exe.
public partial class MainWindow
{
    private void OnAddGameClick(object sender, RoutedEventArgs e) => OpenFileBrowser();

    /// <summary>The Windows file window: still there, as the first choice of the browser ("Procurar no Explorador de Arquivos...").</summary>
    private void AddGameWithDialog()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Escolha o .exe do jogo",
            Filter = "Jogos e atalhos (*.exe)|*.exe",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) != true) return;

        var game = ManualProvider.Add(App.Settings.ManualGames, dialog.FileName, "");
        if (game is null)
        {
            Say("Esse jogo já está na lista, ou o arquivo não é um .exe válido.");
            return;
        }
        App.Store.Save(App.Settings);
        Say($"{game.Name} adicionado.");
        _ = RefreshAsync();
    }
}
