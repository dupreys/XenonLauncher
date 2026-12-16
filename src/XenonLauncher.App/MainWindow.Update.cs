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
            var justUpdated = AppUpdater.JustUpdated;
            AppUpdater.MarkSeen(); // the notes come once: marked before anything else can interrupt
            if (await AppUpdater.AutoUpdateAsync(() => _runs.Values.Any(r => !r.IsApp), text => Say(text))) return; // installing: the launcher is closing
            if (justUpdated) await ShowReleaseNotesAsync(announce: true);
            var info = await AppUpdater.CheckAsync(false);
            if (info is null || _updateNoted) return;
            _updateNoted = true;
            if (AppUpdater.ReadyFile is not null)
                { _notes.Add("Atualização pronta", $"A versão {info.Version.ToString(3)} foi baixada. Abra Perfil > Configurações > Sistema > Atualização para instalar.", ""); UpdateBell(); }
            else
                { _notes.Add("Atualização disponível", $"A versão {info.Version.ToString(3)} saiu. Abra Perfil > Configurações > Sistema > Atualização.", ""); UpdateBell(); }
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or InvalidOperationException) { }
    }

    private async Task ShowReleaseNotesAsync(bool announce)
    {
        var notes = await AppUpdater.NotesAsync();
        if (announce)
        {
            if (notes is null) return;
            var text = notes.Body.Length > 700 ? notes.Body[..700].TrimEnd() + "…" : notes.Body;
            _notes.Add("Novidades da versão " + AppUpdater.CurrentText, text, "");
            UpdateBell();
            Say("XenonLauncher atualizado. Veja as novidades em Configurações > Sistema > Novidades desta versão.");
            return;
        }
        if (notes is null) { Say("Não consegui carregar as novidades agora."); return; }
        OpenReleaseNotes(notes.Body);
    }

    private bool NotesOpen => NotesOverlay.Visibility == Visibility.Visible;

    private void OpenReleaseNotes(string body)
    {
        NotesTitle.Text = XenonLauncher.Core.AppTexts.T("Novidades da versão") + " " + AppUpdater.CurrentText;
        NotesBody.Text = string.IsNullOrWhiteSpace(body) ? XenonLauncher.Core.AppTexts.T("Sem detalhes para esta versão.") : body.Trim();
        NotesHint.Text = XenonLauncher.Core.AppTexts.T("↑ ↓ rolar   ·   B fechar");
        NotesScroll.ScrollToTop();
        NotesOverlay.Visibility = Visibility.Visible;
        Sfx.Play("open");
    }

    private void CloseReleaseNotes()
    {
        NotesOverlay.Visibility = Visibility.Collapsed;
        Sfx.Play("back");
        try { FocusContent(); } catch (InvalidOperationException) { }
    }

    private void HandleNotesButton(GamepadButton button)
    {
        switch (button)
        {
            case GamepadButton.B: case GamepadButton.A: CloseReleaseNotes(); break;
            case GamepadButton.Up: NotesScroll.ScrollToVerticalOffset(NotesScroll.VerticalOffset - 120); break;
            case GamepadButton.Down: NotesScroll.ScrollToVerticalOffset(NotesScroll.VerticalOffset + 120); break;
            case GamepadButton.LeftTrigger: NotesScroll.ScrollToVerticalOffset(NotesScroll.VerticalOffset - 520); break;
            case GamepadButton.RightTrigger: NotesScroll.ScrollToVerticalOffset(NotesScroll.VerticalOffset + 520); break;
        }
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
        Toggle("Atualizar sozinho", "Ao abrir o XenonLauncher, se houver versão nova, ele baixa e instala na hora e reabre sozinho.", () => Cfg.AutoUpdate, v => Cfg.AutoUpdate = v);
        var state = AppUpdater.ReadyFile is not null ? "Pronta para instalar" : AppUpdater.Available is { } a ? "Versão " + a.Version.ToString(3) : "Em dia";
        AddRow("Atualização", AppUpdater.Available is null ? "Procurar uma versão nova agora." : "Baixa e instala a versão nova. O XenonLauncher fecha e reabre sozinho.",
               Text(AppTexts.T(state)), () => _ = UpdateNowAsync());
        AddRow("Novidades desta versão", "Abre a lista com tudo o que mudou na versão " + AppUpdater.CurrentText + ". B fecha.", null, () => _ = ShowReleaseNotesAsync(false));
    }
}
