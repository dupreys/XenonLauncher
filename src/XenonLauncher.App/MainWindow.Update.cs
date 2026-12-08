using System.Windows;
using XenonLauncher.Core;

namespace XenonLauncher.App;

// Fullscreen mode: update notices in the bell, the "Novidades" of a new version and the Atualização rows in Configurações > Sistema.
public partial class MainWindow
{
    private bool _updateNoted;

    private async Task StartUpdateWatchAsync()
    {
        try
        {
            if (AppUpdater.JustUpdated) await ShowReleaseNotesAsync(announce: true);
            AppUpdater.MarkSeen();
            var info = await AppUpdater.CheckAsync(false);
            if (info is null || _updateNoted) return;
            _updateNoted = true;
            if (App.Settings.AutoUpdate && UpdateInstaller.CanInstall(info) && await AppUpdater.DownloadAsync(null))
                { _notes.Add("Atualização pronta", $"A versão {info.Version.ToString(3)} foi baixada. Abra Perfil > Configurações > Sistema > Atualização para instalar.", ""); UpdateBell(); }
            else
                { _notes.Add("Atualização disponível", $"A versão {info.Version.ToString(3)} saiu. Abra Perfil > Configurações > Sistema > Atualização.", ""); UpdateBell(); }
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or InvalidOperationException) { }
    }

    private async Task ShowReleaseNotesAsync(bool announce)
    {
        var notes = await AppUpdater.NotesAsync();
        if (notes is null) { if (!announce) Say("Não consegui carregar as novidades agora."); return; }
        var text = notes.Body.Length > 700 ? notes.Body[..700].TrimEnd() + "…" : notes.Body;
        _notes.Add("Novidades da versão " + AppUpdater.CurrentText, text, "");
        UpdateBell();
        Say(announce ? "XenonLauncher atualizado. Veja as novidades no sino." : "As novidades estão no sino.");
    }

    private async Task UpdateNowAsync()
    {
        if (AppUpdater.Busy) return;
        if (AppUpdater.ReadyFile is null)
        {
            if (AppUpdater.Available is null)
            {
                Say("Procurando atualização…");
                if (await AppUpdater.CheckAsync(true) is null) { Say("O XenonLauncher já está na versão mais recente."); Rebuild(_rowIndex); return; }
            }
            if (AppUpdater.Available is { } info && !UpdateInstaller.CanInstall(info)) { Say("Essa versão não tem instalador verificável. Baixe pela página da release."); return; }
            var last = -1;
            var progress = new Progress<double>(p => { var pct = (int)(p * 100); if (pct / 10 != last / 10) { last = pct; Say($"Baixando a atualização… {pct}%"); } });
            Say("Baixando a atualização…");
            if (!await AppUpdater.DownloadAsync(progress)) { Say("O download da atualização falhou. Tente de novo."); return; }
        }
        if (_runs.Values.Any(r => !r.IsApp)) { Say("Feche o jogo aberto para instalar a atualização. Ela já está baixada."); return; }
        Say("Instalando a atualização. O XenonLauncher vai reabrir sozinho.");
        if (!AppUpdater.RunInstaller()) Say("Não consegui iniciar o instalador.");
    }

    private void BuildUpdateRows()
    {
        Toggle("Verificar atualizações", "Procura uma versão nova uma vez por dia ao abrir o XenonLauncher.", () => Cfg.CheckForUpdates, v => Cfg.CheckForUpdates = v);
        Toggle("Baixar atualizações sozinho", "Quando houver versão nova, baixa o instalador em segundo plano. Você escolhe quando instalar.", () => Cfg.AutoUpdate, v => Cfg.AutoUpdate = v);
        var state = AppUpdater.ReadyFile is not null ? "Pronta para instalar" : AppUpdater.Available is { } a ? "Versão " + a.Version.ToString(3) : "Em dia";
        AddRow("Atualização", AppUpdater.Available is null ? "Procurar uma versão nova agora." : "Baixa e instala a versão nova. O XenonLauncher fecha e reabre sozinho.",
               Text(AppTexts.T(state)), () => _ = UpdateNowAsync());
        AddRow("Novidades desta versão", "Mostra no sino o que mudou na versão " + AppUpdater.CurrentText + ".", null, () => _ = ShowReleaseNotesAsync(false));
    }
}
