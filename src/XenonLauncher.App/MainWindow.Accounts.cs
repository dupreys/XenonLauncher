using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using XenonLauncher.Core;
using XenonLauncher.Core.Epic;
using XenonLauncher.Core.Gog;
using XenonLauncher.Core.Settings;

namespace XenonLauncher.App;

// Settings > Contas: a short list (Steam, Epic, GOG, RetroAchievements and the API keys), each one opening its own submenu with what can be done there.
// Keys and names can be pasted from the clipboard or typed with the launcher's keyboard (controller).
public partial class MainWindow
{
    private string? _acctView;  // null = the list; "steam", "epic", "gog", "ra", "sgdb" or "steamkey" = a submenu
    private int _acctFrom;      // the row of the list that opened the submenu (the focus goes back to it)
    private string? _raStatus;
    private int _raEmuFrom;     // the row of the RetroAchievements menu that opened the list of emulators

    private static readonly Regex KeyPattern = new("^[A-Za-z0-9]{16,64}$", RegexOptions.Compiled);
    private static readonly Regex UserPattern = new(@"^[A-Za-z0-9_.\-]{2,40}$", RegexOptions.Compiled);

    private void OpenAcct(string view)
    {
        _acctFrom = _rowIndex;
        _acctView = view;
        SetScroll.ScrollToTop();
        Rebuild(0);
    }

    /// <summary>B inside a submenu of Contas goes back to the list; false when the list is already showing.</summary>
    private bool AcctBack()
    {
        if (_section != "Integrations" || _acctView is null) return false;
        if (_acctView == "raemu") { _acctView = "ra"; SetScroll.ScrollToTop(); Rebuild(_raEmuFrom); return true; }
        _acctView = null;
        SetScroll.ScrollToTop();
        Rebuild(_acctFrom);
        return true;
    }

    private UIElement Status(string text, bool chevron = true)
    {
        var box = new StackPanel { Orientation = Orientation.Horizontal };
        box.Children.Add(new TextBlock { Text = XenonLauncher.Core.AppTexts.T(text), FontSize = 22, Foreground = (Brush)FindResource("TextSoft"), VerticalAlignment = VerticalAlignment.Center });
        if (chevron) box.Children.Add(new TextBlock { Text = "\uE76C", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 18, Foreground = (Brush)FindResource("TextSoft"), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        return box;
    }

    private void AddHeading(string text)
    {
        SetRows.Children.Add(new TextBlock { Text = XenonLauncher.Core.AppTexts.T(text), FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("TextMuted"), Margin = new Thickness(8, 18, 0, 6), Focusable = false });
    }

    private static string Masked(string? key) => string.IsNullOrEmpty(key) ? "Não definida" : "Definida ✓";

    private void BuildIntegrations()
    {
        switch (_acctView)
        {
            case "steam": BuildSteamAcct(); return;
            case "epic": BuildEpicAcct(); return;
            case "gog": BuildGogAcct(); return;
            case "ra": BuildRaAcct(); return;
            case "raemu": BuildRaEmulators(); return;
            case "sgdb": KeyActions("Chave do SteamGridDB", "Capas melhores para Epic, GOG e jogos adicionados, e wallpapers 3840x1240 para todos os jogos.", "https://www.steamgriddb.com/profile/preferences/api", () => Cfg.SteamGridDbApiKey, v => { Cfg.SteamGridDbApiKey = v; if (v is not null) _ = RefreshAsync(); }); return;
            case "steamkey": KeyActions("Chave da API da Steam", "Opcional: melhora a lista de jogos da Steam.", "https://steamcommunity.com/dev/apikey", () => Cfg.SteamWebApiKey, v => Cfg.SteamWebApiKey = v); return;
        }

        // ---- the list
        var epicOn = EpicTokens.FromJson(Cfg.EpicTokens) is { IsValid: true };
        var gogOn = GogTokens.FromJson(Cfg.GogTokens) is { IsValid: true };
        AddHeading("Contas");
        AddRow("Steam", "A conta da Steam é lida do cliente Steam deste computador. Abra para ver a chave da API, que é opcional.", Status(_profile.SteamId is null ? "Não encontrada" : _profile.Name), () => OpenAcct("steam"), "\uE7FC");
        AddRow("Epic Games", "Entre na sua conta para ver e baixar os seus jogos da Epic pelo launcher. A senha nunca passa pelo launcher.", Status(epicOn ? Cfg.EpicAccountName ?? "Conectada" : "Não conectada"), () => OpenAcct("epic"), "\uE719");
        AddRow("GOG", "Entre na sua conta para ver e baixar os seus jogos da GOG pelo launcher. A senha nunca passa pelo launcher.", Status(gogOn ? Cfg.GogAccountName ?? "Conectada" : "Não conectada"), () => OpenAcct("gog"), "\uE774");
        AddRow("RetroAchievements", "As conquistas dos jogos emulados. Precisa da chave da API e do seu usuário do site retroachievements.org.", Status(RaConnectedText()), () => OpenAcct("ra"), "\uE734");
        AddHeading("Chaves de API");
        AddRow("Chave do SteamGridDB", "Capas melhores para Epic, GOG e jogos adicionados, e wallpapers 3840x1240 para todos os jogos.", Status(Masked(Cfg.SteamGridDbApiKey)), () => OpenAcct("sgdb"), "\uE72E");
        AddRow("Chave da API da Steam", "Opcional: melhora a lista de jogos da Steam e a leitura das conquistas.", Status(Masked(Cfg.SteamWebApiKey)), () => OpenAcct("steamkey"), "\uE72E");
    }

    private string AcctTitle() => _acctView switch
    {
        "steam" => "Steam", "epic" => "Epic Games", "gog" => "GOG", "ra" => "RetroAchievements", "raemu" => "RetroAchievements › Entrar nos emuladores", "sgdb" => "SteamGridDB", "steamkey" => "Chave da API da Steam", _ => "",
    };

    private string RaConnectedText() =>
        XenonLauncher.Core.Emulation.RetroAchievements.HasCredentials(Cfg.RetroAchievementsUser, Cfg.RetroAchievementsKey) ? Cfg.RetroAchievementsUser! : string.IsNullOrEmpty(Cfg.RetroAchievementsKey) ? "Não conectada" : "Falta o usuário";

    // ---- Steam / Epic / GOG ---------------------------------------------------------------------------------------------

    private void BuildSteamAcct()
    {
        AddRow("Conta Steam", "Detectada no cliente Steam deste computador.", Status(_profile.SteamId is null ? "Não encontrada" : _profile.Name, false), null, "\uE77B");
        AddRow("Chave da API da Steam", "Opcional: melhora a lista de jogos da Steam.", Status(Masked(Cfg.SteamWebApiKey)), () => OpenAcct("steamkey"), "\uE72E");
    }

    private void BuildEpicAcct()
    {
        if (EpicTokens.FromJson(Cfg.EpicTokens) is { IsValid: true })
        {
            AddRow("Conta Epic Games", "A conta conectada e quantos jogos já foram lidos.", Status($"{Cfg.EpicAccountName ?? "Conectada"} · {Cfg.EpicLibrary.Count} jogos", false), null, "\uE77B");
            AddRow("Sincronizar a biblioteca", "Lê de novo os jogos da conta.", Glyph("\uE72C"), () => _ = SyncEpicAsync(), "\uE895");
            AddRow("Desconectar da Epic", "Tira a conta deste launcher. Os jogos instalados continuam no computador.", null, () =>
            {
                Cfg.EpicTokens = null; Cfg.EpicAccountName = null; Cfg.EpicLibrary = new(); Cfg.EpicSyncedAt = null;
                App.Store.Save(Cfg);
                Say("Epic desconectada.");
                AcctBack();
            }, "\uE74D");
            return;
        }
        AddRow("Entrar na Epic Games", "Login numa janela do launcher, com teclado para o controle. Sua senha nunca passa pelo launcher.", Glyph("\uE72A"), () => _ = EpicLoginAsync(), "\uE77B");
        if (_epicBrowser)
            AddRow("Colar o código da Epic", "Login aberto no navegador: copie a página inteira (Ctrl+A, Ctrl+C) e aperte aqui.", Glyph("\uE77F"), () => _ = SignInEpicAsync(EpicAccountClient.ExtractAuthCode(ReadClipboard())), "\uE77F");
    }

    private void BuildGogAcct()
    {
        if (GogTokens.FromJson(Cfg.GogTokens) is { IsValid: true })
        {
            AddRow("Conta GOG", "A conta conectada e quantos jogos já foram lidos.", Status($"{Cfg.GogAccountName ?? "Conectada"} · {Cfg.GogLibrary.Count} jogos", false), null, "\uE77B");
            AddRow("Sincronizar a biblioteca", "Lê de novo os jogos da conta.", Glyph("\uE72C"), () => _ = SyncGogAsync(), "\uE895");
            AddRow("Desconectar da GOG", "Tira a conta deste launcher. Os jogos instalados continuam no computador.", null, () =>
            {
                Cfg.GogTokens = null; Cfg.GogAccountName = null; Cfg.GogLibrary = new(); Cfg.GogSyncedAt = null;
                App.Store.Save(Cfg);
                Say("GOG desconectada.");
                AcctBack();
            }, "\uE74D");
            return;
        }
        AddRow("Entrar na GOG", "Login numa janela do launcher, com teclado para o controle. Sua senha nunca passa pelo launcher.", Glyph("\uE72A"), () => _ = GogLoginAsync(), "\uE77B");
        if (_gogBrowser)
            AddRow("Colar o endereço da GOG", "Login aberto no navegador: ao terminar, copie o endereço da página (Ctrl+L, Ctrl+C) e aperte aqui.", Glyph("\uE77F"), () => _ = SignInGogAsync(GogAccountClient.ExtractAuthCode(ReadClipboard())), "\uE77F");
    }

    // ---- API keys -------------------------------------------------------------------------------------------------------

    /// <summary>The rows of one API key: type it with the launcher's keyboard, paste it, open the site that makes it, remove it.</summary>
    private void KeyActions(string title, string help, string url, Func<string?> get, Action<string?> set, Action<string>? afterSet = null)
    {
        var key = get();
        AddRow(title, help, Status(Masked(key), false), null, "\uE72E");
        AddRow("Digitar a chave", "Com o teclado do launcher (funciona no controle).", Glyph("\uE765"), () => PromptText("", v => SaveKey(v, set, afterSet)), "\uE765");
        AddRow("Colar a chave copiada", "Copie a chave no site e aperte A.", Glyph("\uE77F"), () => SaveKey(ReadClipboard(), set, afterSet), "\uE77F");
        AddRow("Abrir o site da chave", url.Replace("https://", ""), Glyph("\uE8A7"), () => OpenUrl(url), "\uE8A7");
        if (!string.IsNullOrEmpty(key))
            AddRow("Remover a chave", "Apaga a chave salva neste computador.", null, () => { set(null); App.Store.Save(Cfg); Say("Chave removida."); Rebuild(_rowIndex); }, "\uE74D");
    }

    private void SaveKey(string? value, Action<string?> set, Action<string>? afterSet)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text) || !KeyPattern.IsMatch(text)) { Say("Essa chave não parece certa. Use só letras e números, sem espaços."); Rebuild(_rowIndex); return; }
        set(text);
        App.Store.Save(Cfg);
        Say("Chave salva.");
        Rebuild(_rowIndex);
        afterSet?.Invoke(text);
    }

    // ---- RetroAchievements ----------------------------------------------------------------------------------------------

    private void BuildRaAcct()
    {
        var user = Cfg.RetroAchievementsUser;
        var key = Cfg.RetroAchievementsKey;
        var both = XenonLauncher.Core.Emulation.RetroAchievements.HasCredentials(user, key);
        if (both && _raStatus is null) _ = CheckRaAsync(quiet: true); // opening the menu already looks the profile up
        AddRow("Conta do RetroAchievements", both ? "O launcher confere sozinho se o usuário e a chave funcionam. Aperte A para conferir de novo." : "Coloque a chave e o usuário. O launcher tenta descobrir o usuário sozinho.", Status(_raStatus ?? (both ? "Não verificada" : "Não conectada"), false), both ? () => _ = CheckRaAsync() : null, "\uE73E");
        AddRow("Chave da API", "Em retroachievements.org > Configurações > Chaves.", Status(Masked(key)), () => PromptText("", v => SaveKey(v, k => Cfg.RetroAchievementsKey = k, OnRaKeySaved), label: "Chave da API do RetroAchievements"), "\uE72E");
        AddRow("Colar a chave copiada", "Copie a chave no site e aperte A.", Glyph("\uE77F"), () => SaveKey(ReadClipboard(), k => Cfg.RetroAchievementsKey = k, OnRaKeySaved), "\uE77F");
        AddRow("Usuário", "O nome da sua conta no site. Aperte A para digitar com o teclado do launcher.", Status(string.IsNullOrEmpty(user) ? "Não definido" : user, false), () => PromptText(user ?? "", SaveRaUser, label: "Usuário do RetroAchievements"), "\uE77B");
        var emusForPw = XenonLauncher.Core.Emulation.EmulatorAccounts.Supported(Cfg.Emulators);
        if (emusForPw.Count > 0)
            AddRow("Senha", "A senha do site retroachievements.org, para ligar as conquistas nos emuladores (RetroArch, PCSX2, Dolphin, DuckStation). Ela não fica salva: só um token vai para as configurações dos emuladores. Ao confirmar, as conquistas são ligadas em todos eles. Feche os emuladores antes.",
                Status(HasEmulatorToken(user ?? "") ? "Definida ✓" : "Não definida", false), () =>
                {
                    if (string.IsNullOrEmpty(user)) { Say("Defina o usuário primeiro."); return; }
                    var open = emusForPw.FirstOrDefault(XenonLauncher.Core.Emulation.EmulatorAccounts.IsRunning);
                    if (open is not null) { Say("Feche o " + XenonLauncher.Core.Emulation.EmulatorAccounts.DisplayName(open) + " e tente de novo."); return; }
                    PromptText("", pw => _ = ConnectEmulatorsAsync(user, pw, emusForPw), secret: true, label: "Senha do RetroAchievements");
                }, "\uE72E");
        AddRow("Abrir o site da chave", "retroachievements.org/controlpanel.php", Glyph("\uE8A7"), () => OpenUrl("https://retroachievements.org/controlpanel.php"), "\uE8A7");
        var emus = XenonLauncher.Core.Emulation.EmulatorAccounts.Supported(Cfg.Emulators);
        if (emus.Count > 0 && !string.IsNullOrEmpty(user))
        {
            var onCount = emus.Count(e => XenonLauncher.Core.Emulation.EmulatorAccounts.IsOn(e, user));
            AddRow("Entrar nos emuladores", "Escolha em quais emuladores ligar as conquistas: RetroArch, PCSX2, Dolphin e DuckStation (o DuckStation precisa estar em modo portátil, com um portable.txt na pasta dele). As conquistas aparecem no próprio emulador enquanto você joga e entram no launcher.",
                Status(_raArchStatus ?? (onCount == 0 ? "Desativado" : $"Ativado em {onCount} de {emus.Count} ✓")), () => { _raEmuFrom = _rowIndex; _acctView = "raemu"; SetScroll.ScrollToTop(); Rebuild(0); }, "\uE72E");
        }
        if (!string.IsNullOrEmpty(user) || !string.IsNullOrEmpty(key))
            AddRow("Desconectar do RetroAchievements", "Apaga o usuário e a chave deste computador.", null, () =>
            {
                Cfg.RetroAchievementsUser = null; Cfg.RetroAchievementsKey = null; Cfg.RetroAchievementsToken = null; Cfg.RetroAchievementsTokenUser = null;
                App.Store.Save(Cfg);
                XenonLauncher.Core.Emulation.RetroAchievements.Reset();
                _raStatus = null;
                Say("RetroAchievements desconectado.");
                Rebuild(0);
            }, "\uE74D");
    }

    private string? _raArchStatus;

    /// <summary>The list of emulators that can be signed in: each one is turned on or off by itself, or all together.</summary>
    private void BuildRaEmulators()
    {
        var user = Cfg.RetroAchievementsUser ?? "";
        var emus = XenonLauncher.Core.Emulation.EmulatorAccounts.Supported(Cfg.Emulators);
        var hasToken = HasEmulatorToken(user);
        foreach (var emu in emus)
        {
            var e = emu;
            var on = XenonLauncher.Core.Emulation.EmulatorAccounts.IsOn(e, user);
            AddRow(XenonLauncher.Core.Emulation.EmulatorAccounts.DisplayName(e), on ? "Ligado: aperte A para desligar as conquistas neste emulador." : "Desligado: aperte A para ligar as conquistas neste emulador.",
                Status(on ? "Ativado ✓" : "Desativado", false), () => ToggleEmulator(user, e, on), on ? "\uE73E" : "\uE7FC");
        }
        AddRow("Ativar em todos", hasToken ? "Liga as conquistas em todos os emuladores acima." : "Liga as conquistas em todos os emuladores acima. Pede a senha do site uma vez (ela não fica salva, só um token).", Glyph("\uE73E"), () => ActivateEmulators(user, emus), "\uE73E");
        AddRow("Desligar em todos", "Desliga as conquistas nos emuladores e apaga o token das configurações deles.", null, () =>
        {
            var failed = new List<string>();
            foreach (var e in emus.Where(e => XenonLauncher.Core.Emulation.EmulatorAccounts.IsOn(e, user)))
                if (!XenonLauncher.Core.Emulation.EmulatorAccounts.Apply(e, null, null, out var why)) failed.Add(why);
            _raArchStatus = null;
            Say(failed.Count == 0 ? "Conquistas desligadas nos emuladores." : failed[0]);
            Rebuild(_rowIndex);
        }, "\uE74D");
        if (hasToken)
            AddRow("Entrar de novo com a senha", "Use se você trocou a senha do site ou se um emulador não aceitou o login. Apaga o token guardado e pede a senha de novo.", Glyph("\uE72E"), () =>
            {
                Cfg.RetroAchievementsToken = null; Cfg.RetroAchievementsTokenUser = null; App.Store.Save(Cfg);
                Say("Token apagado. Aperte em Ativar para entrar com a senha.");
                Rebuild(_rowIndex);
            }, "\uE72E");
    }

    private bool HasEmulatorToken(string user) =>
        !string.IsNullOrEmpty(Cfg.RetroAchievementsToken) && string.Equals(Cfg.RetroAchievementsTokenUser, user, StringComparison.OrdinalIgnoreCase);

    private void ToggleEmulator(string user, XenonLauncher.Core.Emulation.EmulatorEntry e, bool on)
    {
        var name = XenonLauncher.Core.Emulation.EmulatorAccounts.DisplayName(e);
        if (on)
        {
            Say(XenonLauncher.Core.Emulation.EmulatorAccounts.Apply(e, null, null, out var why) ? "Conquistas desligadas no " + name + "." : why);
            Rebuild(_rowIndex);
            return;
        }
        ActivateEmulators(user, new List<XenonLauncher.Core.Emulation.EmulatorEntry> { e });
    }

    /// <summary>Turns the achievements on in the given emulators: with the token of an earlier sign-in, or asking for the password once to get it.</summary>
    private void ActivateEmulators(string user, List<XenonLauncher.Core.Emulation.EmulatorEntry> targets)
    {
        var open = targets.FirstOrDefault(XenonLauncher.Core.Emulation.EmulatorAccounts.IsRunning);
        if (open is not null) { Say("Feche o " + XenonLauncher.Core.Emulation.EmulatorAccounts.DisplayName(open) + " e tente de novo."); return; }
        if (HasEmulatorToken(user)) { ApplyEmulators(user, Cfg.RetroAchievementsToken!, targets); return; }
        // an emulator already signed in as this user (RetroArch, for one) has the token: no password needed
        if (XenonLauncher.Core.Emulation.EmulatorAccounts.FindToken(Cfg.Emulators, user) is { } known)
        {
            Cfg.RetroAchievementsToken = known; Cfg.RetroAchievementsTokenUser = user; App.Store.Save(Cfg);
            ApplyEmulators(user, known, targets);
            return;
        }
        Say("Digite a senha do site do RetroAchievements. Ela não fica salva: só o token vai para o emulador.");
        PromptText("", pw => _ = ConnectEmulatorsAsync(user, pw, targets), secret: true, label: "Senha do RetroAchievements");
    }

    /// <summary>Signs in at retroachievements.org with the password (kept only for this call), keeps the token and writes it into the given emulators.</summary>
    private async Task ConnectEmulatorsAsync(string user, string password, List<XenonLauncher.Core.Emulation.EmulatorEntry> targets)
    {
        if (string.IsNullOrWhiteSpace(password)) { Say("Digite a senha do RetroAchievements."); return; }
        Say("Entrando no RetroAchievements…");
        var (ok, token, message) = await XenonLauncher.Core.Emulation.RetroArchAccount.LoginAsync(LibraryService.Web, user, password);
        password = "";
        if (!ok || token is null) { Say(message); return; }
        Cfg.RetroAchievementsToken = token;
        Cfg.RetroAchievementsTokenUser = user;
        App.Store.Save(Cfg);
        ApplyEmulators(user, token, targets);
    }

    private void ApplyEmulators(string user, string token, List<XenonLauncher.Core.Emulation.EmulatorEntry> targets)
    {
        var done = new List<string>();
        var problems = new List<string>();
        foreach (var e in targets)
        {
            var okApply = XenonLauncher.Core.Emulation.EmulatorAccounts.Apply(e, user, token, out var why);
            XboxMode.Note($"Conquistas nos emuladores: {XenonLauncher.Core.Emulation.EmulatorAccounts.DisplayName(e)} ({e.ExePath}) -> {(okApply ? "gravado em " : "não gravado: ")}{why}");
            if (okApply) done.Add(XenonLauncher.Core.Emulation.EmulatorAccounts.DisplayName(e));
            else problems.Add(why);
        }
        _raArchStatus = null;
        Say(done.Count > 0 ? "Conquistas ativadas em: " + string.Join(", ", done) + (problems.Count > 0 ? ". " + problems[0] : ".") : problems.FirstOrDefault() ?? "Não foi possível ativar.");
        if (SettingsPage.Visibility == Visibility.Visible && _acctView is "raemu" or "ra") Rebuild(_rowIndex);
    }

    private void OnRaKeySaved(string key)
    {
        XenonLauncher.Core.Emulation.RetroAchievements.Reset();
        _raStatus = null;
        if (string.IsNullOrEmpty(Cfg.RetroAchievementsUser)) _ = GuessRaUserAsync(); else _ = CheckRaAsync();
    }

    private void SaveRaUser(string value)
    {
        if (!UserPattern.IsMatch(value)) { Say("Esse usuário não parece certo. Use só letras, números, ponto, traço e sublinhado."); Rebuild(_rowIndex); return; }
        Cfg.RetroAchievementsUser = value;
        if (!string.Equals(Cfg.RetroAchievementsTokenUser, value, StringComparison.OrdinalIgnoreCase)) { Cfg.RetroAchievementsToken = null; Cfg.RetroAchievementsTokenUser = null; }
        App.Store.Save(Cfg);
        XenonLauncher.Core.Emulation.RetroAchievements.Reset();
        _raStatus = null;
        Rebuild(_rowIndex);
        if (!string.IsNullOrEmpty(Cfg.RetroAchievementsKey)) _ = CheckRaAsync();
    }

    /// <summary>With the key saved and no user name yet: tries the names the launcher already knows (Steam, Epic, GOG, Windows); if none is accepted, asks for the name with the keyboard.</summary>
    private async Task GuessRaUserAsync()
    {
        _raStatus = AppTexts.T("Procurando o seu usuário…");
        Say("Procurando o seu usuário no RetroAchievements…");
        if (SettingsPage.Visibility == Visibility.Visible) Rebuild(_rowIndex);
        var candidates = new[] { _profile.SteamId is null ? null : _profile.Name, Cfg.EpicAccountName, Cfg.GogAccountName, Environment.UserName }
            .Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!.Trim()).Where(n => UserPattern.IsMatch(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var name in candidates)
        {
            var (ok, message, canonical) = await XenonLauncher.Core.Emulation.RetroAchievements.VerifyAsync(LibraryService.Web, name, Cfg.RetroAchievementsKey);
            if (!ok || canonical is null) continue;
            Cfg.RetroAchievementsUser = canonical;
            App.Store.Save(Cfg);
            XenonLauncher.Core.Emulation.RetroAchievements.Reset();
            _raStatus = "✓ " + message;
            Say("Usuário reconhecido: " + canonical);
            if (SettingsPage.Visibility == Visibility.Visible) Rebuild(_rowIndex);
            return;
        }
        _raStatus = null;
        Say("Não consegui descobrir o usuário. Digite o seu nome de usuário do RetroAchievements.");
        if (SettingsPage.Visibility == Visibility.Visible && _acctView == "ra") { Rebuild(_rowIndex); PromptText("", SaveRaUser); }
    }

    /// <summary>Asks retroachievements.org whether the saved user and key work, and shows the answer in the account row.</summary>
    private async Task CheckRaAsync(bool quiet = false)
    {
        _raStatus = AppTexts.T("Verificando…");
        if (!quiet)
        {
            Say("Verificando a conta do RetroAchievements…");
            if (SettingsPage.Visibility == Visibility.Visible) Rebuild(_rowIndex);
        }
        var (ok, message, _) = await XenonLauncher.Core.Emulation.RetroAchievements.VerifyAsync(LibraryService.Web, Cfg.RetroAchievementsUser, Cfg.RetroAchievementsKey);
        _raStatus = (ok ? "✓ " : "✗ ") + AppTexts.T(message);
        if (!quiet || !ok) Say(ok ? "RetroAchievements conectado." : message);
        if (SettingsPage.Visibility == Visibility.Visible && _acctView == "ra") Rebuild(_rowIndex);
    }
}
