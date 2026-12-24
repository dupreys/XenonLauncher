using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using XenonLauncher.Core;
using XenonLauncher.Core.Epic;
using XenonLauncher.Core.Gog;
using XenonLauncher.Core.Settings;
using XenonLauncher.Core.Steam;

namespace XenonLauncher.App;

// Settings screen: System, Interface and Integrations (Steam, Epic, GOG, SteamGridDB).
public partial class MainWindow
{
    private string _section = "General";
    private int _rowIndex;
    private bool _modesOpen; // the list of screen modes is open in place of the System rows
    private bool _hideOpen; // the list of pages and tabs to hide is open in place of the Aparência rows
    private bool _langOpen; // the language list is open in place of the Interface rows
    private UIElement? _settingsOrigin;

    private static AppSettings Cfg => App.Settings;

    // ---- Look options that apply right away ------------------------------------------------------------

    private void UpdateClock()
    {
        // Invariant culture: in Portuguese the AM/PM marker is empty, so "3:20 PM" lost its "PM" and looked the same as 24 hours.
        Clock.Text = DateTime.Now.ToString(Cfg.Clock12Hour ? "h:mm tt" : "HH:mm", System.Globalization.CultureInfo.InvariantCulture);
    }

    // The screens were drawn for 1920x1080 (in Windows' own units). Smaller or larger screens (a 1366x768 laptop, a 4K TV at 100%)
    // scale the whole interface by the same factor, so it looks the same everywhere and never overflows.
    private const double DesignWidth = 1920, DesignHeight = 1080;

    private void ApplyScale()
    {
        if (ActualWidth < 100 || ActualHeight < 100) return;
        var scale = Math.Min(ActualWidth / DesignWidth, ActualHeight / DesignHeight);
        scale *= Cfg.UiScale / 200.0; // Escala da interface: 200% is the size the screens were drawn for, 100% is half of it
        scale = Math.Clamp(scale, 0.35, 2.5);
        if (Math.Abs(scale - 1) < 0.02) scale = 1; // exactly the design size: no transform, sharpest text
        Root.LayoutTransform = scale == 1 ? Transform.Identity : new ScaleTransform(scale, scale);
    }

    /// <summary>Makes the library tiles share the row exactly (no empty strip on the right, on any screen width).</summary>
    private void FitTiles()
    {
        if (LibraryGrid.Parent is not FrameworkElement host || host.ActualWidth < 400) return;
        var rowWidth = host.ActualWidth + 16; // the tile panels have a -16 right margin that absorbs the last gap
        LibraryGrid.Resources["TileSize"] = FitSize(rowWidth, 280);
        AppsPanel.Resources["AppSize"] = FitSize(rowWidth, 260);
    }

    private static double FitSize(double rowWidth, double wanted)
    {
        var columns = Math.Max(2, (int)Math.Round(rowWidth / (wanted + 16)));
        return Math.Floor(rowWidth / columns - 16.5);
    }

    /// <summary>
    /// A press on the controller hides the pointer and makes the launcher ignore the mouse; moving the real mouse brings it back.
    /// While the controller is the mouse (Select + R3) the launcher answers to the mouse as usual.
    /// </summary>
    private bool _padOnly;
    private Point _padOnlyMouse;

    private void ApplyMouseMode()
    {
        Cursor = _padOnly ? Cursors.None : null;
        ForceCursor = _padOnly; // also overrides the "hand" cursor the buttons ask for
        Root.IsHitTestVisible = !_padOnly;
    }

    private void EnterPadMode()
    {
        if (_padOnly || _mouseMode.Active) return;
        _padOnly = true;
        _padOnlyMouse = Mouse.GetPosition(this);
        ApplyMouseMode();
    }

    private void OnRealMouseMove(object sender, MouseEventArgs e)
    {
        if (!_padOnly) return;
        var at = e.GetPosition(this);
        if (Math.Abs(at.X - _padOnlyMouse.X) < 4 && Math.Abs(at.Y - _padOnlyMouse.Y) < 4) return;
        _padOnly = false;
        ApplyMouseMode();
    }

    private void ApplyLook()
    {
        ApplyMouseMode();
        ApplyAccent();
        ApplyHomeStyle();
        ApplyMenuVisibility();
        Clock.Visibility = ClockDivider.Visibility = Cfg.ShowClock ? Visibility.Visible : Visibility.Collapsed;
        UpdateClock();
        ShowHints();
        Sfx.Enabled = Cfg.UiSounds;
        Sfx.Warm();
        Sfx.SetVolume(Cfg.UiVolume);
        ApplyScale();
    }

    /// <summary>Paints the interface with the chosen highlight colour, including the soft glow behind the pages.</summary>
    private void ApplyAccent()
    {
        AccentTheme.Apply(Cfg.AccentColor);
        var color = (Color)ColorConverter.ConvertFromString(AccentTheme.Of(Cfg.AccentColor).Main);
        var clear = Color.FromArgb(0, color.R, color.G, color.B);
        AmbientStopA.BeginAnimation(GradientStop.ColorProperty, null); AmbientStopB.BeginAnimation(GradientStop.ColorProperty, null);
        TintStopA.BeginAnimation(GradientStop.ColorProperty, null); TintStopB.BeginAnimation(GradientStop.ColorProperty, null);
        AmbientStopA.Color = color; AmbientStopB.Color = clear;
        TintStopA.Color = color; TintStopB.Color = clear;
        LogoGlow.Color = color;
    }

    private UIElement AccentSwatch()
    {
        var p = AccentTheme.Of(Cfg.AccentColor);
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Margin = new Thickness(0, 0, 10, 0), Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(p.Main)) });
        row.Children.Add(Text(p.Name));
        return row;
    }

    private void StepUiScale(int delta)
    {
        Cfg.UiScale = Math.Clamp(Cfg.UiScale + delta, 100, 200);
        App.Store.Save(Cfg);
        ApplyScale();
        FitTiles();
        Rebuild(_rowIndex);
    }

    private void SaveSort()
    {
        Cfg.LibrarySort = _sort switch { SortMode.Name => "Name", SortMode.Size => "Size", _ => "Recent" };
        App.Store.Save(Cfg);
    }

    // ---- Open and close ----------------------------------------------------------------------------------------

    private void OpenSettings()
    {
        _settingsOrigin = ProfileButton;
        SetName.Text = _profile.Name;
        SetLetter.Text = AvatarLetter.Text;
        SetAvatar.Source = AvatarImage.Source;
        SettingsPage.Visibility = Visibility.Visible;
        UpdatePageEnabled();
        SelectSection("General");
        Translator.Refresh(SettingsPage);
        Dispatcher.BeginInvoke(new Action(() => SecGeneral.Focus()), DispatcherPriority.Loaded);
    }

    private void CloseSettings(bool restoreFocus = true)
    {
        if (SettingsPage.Visibility != Visibility.Visible) return;
        SettingsPage.Visibility = Visibility.Collapsed;
        UpdatePageEnabled();
        _ = RefreshNotInstalledAsync(); // an account connected or the option changed in Settings
        if (restoreFocus)
            Dispatcher.BeginInvoke(new Action(() => { if (_detail is not null) DetailPlay.Focus(); else ProfileButton.Focus(); }), DispatcherPriority.Loaded);
    }

    private void OnSettingsClose(object sender, RoutedEventArgs e) => CloseSettings();

    private void OnSectionClick(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string tag }) { SelectSection(tag); FocusRow(0); }
    }

    private void OnSectionFocus(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: string tag }) return;
        if (tag != _section) SelectSection(tag); else ShowSectionInfo(tag);
    }

    private void SelectSection(string tag)
    {
        _section = tag;
        _langOpen = false;
        _hideOpen = false;
        _emuView = null;
        _acctView = null;
        _modesOpen = false;
        _storageDrive = null;
        SecGeneral.IsChecked = tag == "General";
        SecLook.IsChecked = tag == "Look";
        SecGames.IsChecked = tag == "Games";
        SecEmu.IsChecked = tag == "Emulators";
        SecIntegrations.IsChecked = tag == "Integrations";
        SecStorage.IsChecked = tag == "Storage";
        SecSystem.IsChecked = tag == "System";
        SetTitle.Text = XenonLauncher.Core.AppTexts.T(SectionName(tag));
        SetScroll.ScrollToTop();
        BuildRows();
        ShowSectionInfo(tag);
    }

    private void FocusRow(int index)
    {
        if (SetRows.Children.Count == 0) return;
        index = Math.Clamp(index, 0, SetRows.Children.Count - 1);
        // a heading cannot take the focus: use the next row (or the one before when there is none after it)
        var row = SetRows.Children.OfType<Button>().FirstOrDefault(b => SetRows.Children.IndexOf(b) >= index) ?? SetRows.Children.OfType<Button>().LastOrDefault();
        row?.Focus();
    }

    // ---- Rows -------------------------------------------------------------------------------------------------------

    private void Rebuild(int keepIndex)
    {
        BuildRows();
        Dispatcher.BeginInvoke(new Action(() => FocusRow(keepIndex)), DispatcherPriority.Loaded);
    }

    private void BuildRows()
    {
        SetRows.Children.Clear();
        _rowInfo.Clear();
        SetInfo.Visibility = Visibility.Visible;
        switch (_section)
        {
            case "General": BuildGeneral(); break;
            case "Look": BuildLook(); break;
            case "Games": BuildGames(); break;
            case "Emulators": BuildEmulators(); break;
            case "Integrations": BuildIntegrations(); break;
            case "Storage": BuildStorage(); break;
            default: BuildSystem(); break;
        }
        Translator.Refresh(SetRows); // at once, so no text shows in Portuguese first
    }

    /// <summary>One row: title, optional second line, something on the right, and what a press does.</summary>
    private void AddRow(string title, string? sub, UIElement? right, Action? click, string? icon = null)
    {
        var index = SetRows.Children.Count;
        var compact = _section == "Integrations" || (sub is not null && sub.Length > 64); // long explanations go to the panel on the right (Contas: all of them)
        icon ??= _langOpen || _modesOpen ? null : RowIcon(title);
        var grid = new Grid();
        if (icon is not null)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
            grid.Children.Add(new TextBlock { Text = icon, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 28, Foreground = (Brush)FindResource("TextSoft"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left });
        }
        var first = icon is not null ? 1 : 0;
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(texts, first);
        texts.Children.Add(new TextBlock { Text = XenonLauncher.Core.AppTexts.T(title), FontSize = 26, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        if (!string.IsNullOrEmpty(sub) && !compact)
            texts.Children.Add(new TextBlock { Text = XenonLauncher.Core.AppTexts.T(sub), FontSize = 19, Foreground = (Brush)FindResource("TextMuted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        grid.Children.Add(texts);
        if (right is not null)
        {
            Grid.SetColumn((FrameworkElement)right, first + 1);
            ((FrameworkElement)right).Margin = new Thickness(24, 0, 4, 0);
            ((FrameworkElement)right).VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(right);
        }

        var button = new Button { Style = (Style)FindResource("SettingRow"), Content = grid, Focusable = click is not null || true };
        button.Click += (_, _) => { _rowIndex = index; click?.Invoke(); };
        _rowInfo[button] = (title, sub, icon, right is null ? null : OnlyReadable(FirstText(right)));
        button.GotKeyboardFocus += (_, _) =>
        {
            // keep the focused row inside the visible part of the list
            button.BringIntoView();
            ShowRowInfo(button);
        };
        SetRows.Children.Add(button);
    }

    private readonly Dictionary<Button, (string Title, string? Sub, string? Icon, string? Value)> _rowInfo = new();

    private static string? FirstText(UIElement element) => element switch
    {
        TextBlock t => t.Text,
        Panel p => p.Children.OfType<TextBlock>().FirstOrDefault(t => t.FontFamily.Source != "Segoe MDL2 Assets")?.Text,
        _ => null,
    };

    /// <summary>The panel on the right of Contas: what the focused row is and what it does.</summary>
    /// <summary>The value of a row for the side panel: icon glyphs (private-use characters) are not text and are left out.</summary>
    private static string? OnlyReadable(string? text) => string.IsNullOrWhiteSpace(text) || text.Any(c => c is >= '\uE000' and <= '\uF8FF') ? null : text;

    private void ShowRowInfo(Button row)
    {
        if (!_rowInfo.TryGetValue(row, out var info)) return;
        var path = XenonLauncher.Core.AppTexts.T(SectionName(_section));
        if (_section == "Integrations" && _acctView is not null) path += " › " + XenonLauncher.Core.AppTexts.T(AcctTitle());
        SetInfoPath.Text = path;
        SetInfoList.Visibility = Visibility.Collapsed;
        SetInfoIcon.Text = info.Icon ?? "";
        SetInfoIcon.Visibility = info.Icon is null ? Visibility.Collapsed : Visibility.Visible;
        SetInfoTitle.Text = XenonLauncher.Core.AppTexts.T(info.Title);
        SetInfoBody.Text = string.IsNullOrEmpty(info.Sub) ? "" : XenonLauncher.Core.AppTexts.T(info.Sub);
        SetInfoBody.Visibility = string.IsNullOrEmpty(info.Sub) ? Visibility.Collapsed : Visibility.Visible;
        SetInfoValue.Text = info.Value is null ? "" : XenonLauncher.Core.AppTexts.T(info.Value);
        SetInfoValue.Visibility = string.IsNullOrEmpty(info.Value) ? Visibility.Collapsed : Visibility.Visible;
    }

    private static string SectionName(string tag) => tag switch { "General" => "Geral", "Look" => "Aparência", "Games" => "Jogos", "Emulators" => "Emuladores", "Integrations" => "Contas", "Storage" => "Armazenamento", _ => "Sistema" };

    private static string SectionIcon(string tag) => tag switch { "General" => "\uE80F", "Look" => "\uE790", "Games" => "\uE7FC", "Emulators" => "\uE7F4", "Integrations" => "\uE77B", "Storage" => "\uEDA2", _ => "\uE713" };

    private static string SectionAbout(string tag) => tag switch
    {
        "General" => "O dia a dia do launcher: idioma, modo de início, ordem da biblioteca, relógio, dicas dos botões e sons.",
        "Look" => "O visual do launcher: tela inicial, escala da interface, cor de destaque e quais páginas e abas aparecem.",
        "Games" => "Como os jogos abrem e se comportam: menu dentro do jogo, Quick Resume, overlay de desempenho e pop-ups de conquista.",
        "Emulators" => "Os seus emuladores e as pastas de ROMs de cada plataforma, para jogar os clássicos pelo launcher.",
        "Integrations" => "As suas contas (Steam, Epic, GOG e RetroAchievements) e as chaves de API.",
        "Storage" => "Os seus discos: espaço livre, quanto os jogos ocupam e quais jogos estão em cada um.",
        _ => "Tela, energia, atualizações, diagnóstico e os dados do XenonLauncher.",
    };

    /// <summary>The panel while a section of the left menu is selected: what is inside it (the options are listed from the rows just built).</summary>
    private void ShowSectionInfo(string tag)
    {
        SetInfoPath.Text = XenonLauncher.Core.AppTexts.T("Ajustes");
        SetInfoIcon.Text = SectionIcon(tag);
        SetInfoIcon.Visibility = Visibility.Visible;
        SetInfoTitle.Text = XenonLauncher.Core.AppTexts.T(SectionName(tag));
        SetInfoBody.Text = XenonLauncher.Core.AppTexts.T(SectionAbout(tag));
        SetInfoBody.Visibility = Visibility.Visible;
        SetInfoValue.Visibility = Visibility.Collapsed;
        var names = SetRows.Children.OfType<Button>().Select(b => _rowInfo.TryGetValue(b, out var i) ? i.Title : null).OfType<string>().Where(t => t != "Voltar").Take(9).ToList();
        SetInfoList.Text = string.Join("\n", names.Select(n => "•  " + XenonLauncher.Core.AppTexts.T(n)));
        SetInfoList.Visibility = names.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>An icon for a row of the settings, picked from its title.</summary>
    private string RowIcon(string title)
    {
        var t = title.ToLowerInvariant();
        (string Key, string Glyph)[] map =
        {
            ("resolu", "\uE7F4"), ("disco", "\uEDA2"), ("cartão", "\uEDA2"), ("dormir", "\uE708"), ("suspen", "\uE708"), ("pasta", "\uE838"), ("rom", "\uE838"), ("cache", "\uE74D"), ("remover", "\uE74D"), ("limpar", "\uE74D"),
            ("xbox", "\uE7FC"), ("diagn", "\uE9D9"), ("atualiz", "\uE895"), ("versão", "\uE946"), ("novidades", "\uE946"), ("informa", "\uE946"), ("estado", "\uE946"), ("idioma", "\uE774"),
            ("iniciar", "\uE7F4"), ("modo", "\uE7F4"), ("ordem", "\uE8CB"), ("ocult", "\uE7B3"), ("relógio", "\uE823"), ("dica", "\uE897"), ("sons", "\uE767"), ("volume", "\uE767"),
            ("cor ", "\uE790"), ("visual", "\uE790"), ("escala", "\uE740"), ("tamanho", "\uE740"), ("posição", "\uE7C9"), ("overlay", "\uE9D2"), ("fps", "\uE9D2"), ("memória", "\uE9D2"),
            ("quick resume", "\uE768"), ("abertos", "\uE768"), ("testar", "\uE768"), ("menu", "\uE765"), ("atalho", "\uE765"), ("pop-up", "\uE734"), ("conquista", "\uE734"), ("emulador", "\uE7FC"),
            ("núcleo", "\uE7FC"), ("plataforma", "\uE7FC"), ("jogos", "\uE7FC"), ("adicionar", "\uE710"), ("voltar", "\uE72B"), ("argumentos", "\uE756"), ("abre", "\uE8A7"), ("aba ", "\uE8A5"), ("página", "\uE8A5"),
        };
        foreach (var (key, glyph) in map) if (t.Contains(key, StringComparison.Ordinal)) return glyph;
        return SectionIcon(_section);
    }

    private static UIElement Switch(bool on)
    {
        var track = new Border
        {
            Width = 76, Height = 40, CornerRadius = new CornerRadius(20),
            Background = on ? (Brush)Application.Current.FindResource("AccentGrad") : new SolidColorBrush(Color.FromRgb(0x3A, 0x41, 0x52)),
        };
        track.Child = new Ellipse
        {
            Width = 30, Height = 30, Fill = Brushes.White, Margin = new Thickness(5, 0, 5, 0),
            HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
        };
        return track;
    }

    private UIElement Text(string value) => new TextBlock { Text = XenonLauncher.Core.AppTexts.T(value), FontSize = 22, Foreground = (Brush)FindResource("TextSoft") };

    private UIElement Glyph(string glyph) => new TextBlock { Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 22, Foreground = (Brush)FindResource("TextSoft") };

    private void Toggle(string title, string? sub, Func<bool> get, Action<bool> set, Action? after = null)
    {
        AddRow(title, sub, Switch(get()), () =>
        {
            set(!get());
            App.Store.Save(Cfg);
            after?.Invoke();
            Rebuild(_rowIndex);
        });
        if (SetRows.Children[^1] is Button last && _rowInfo.TryGetValue(last, out var info)) _rowInfo[last] = info with { Value = get() ? "Ligado" : "Desligado" };
    }

    // ---- System ---------------------------------------------------------------------------------------------------------

    private void BuildStorage()
    {
        if (_storageDrive is not null) { BuildStorageDrive(); return; }
        BuildStorageRows();
        if (SetRows.Children.Count == 0) AddRow("Nenhum disco encontrado", "O Windows não mostrou nenhum disco para o launcher ler.", null, null);
    }

    private void BuildSystem()
    {
        if (_modesOpen) { BuildModeList(); return; }
        if (DisplayModes.List().Count > 1)
            AddRow("Resolução da tela", "Muda a resolução e a taxa de atualização do monitor principal. Você tem 15 segundos para confirmar; sem resposta, volta ao que era.", Text(DisplayModes.Current()?.ToString() ?? ""), () =>
            {
                _modesOpen = true;
                var all = DisplayModes.List();
                Rebuild(Math.Max(0, all.FindIndex(m => m == DisplayModes.Current())));
            });
        AddRow("Dormir ao ficar parado (na bateria)", "Sem mexer no controle, teclado ou mouse por esse tempo, o PC dorme sozinho. Um aviso de 30 segundos aparece antes, e qualquer botão cancela. Os jogos abertos são pausados antes, se \"Pausar jogos ao dormir\" estiver ligado.", Text(IdleChoiceName(Cfg.IdleSleepBattery)), () => { Cfg.IdleSleepBattery = NextIdleChoice(Cfg.IdleSleepBattery); App.Store.Save(Cfg); Rebuild(_rowIndex); });
        AddRow("Dormir ao ficar parado (na tomada)", "O mesmo, quando o PC está ligado na tomada. Um vídeo ou outro programa que peça para manter a tela ligada impede o sono (menos com um jogo aberto).", Text(IdleChoiceName(Cfg.IdleSleepPlugged)), () => { Cfg.IdleSleepPlugged = NextIdleChoice(Cfg.IdleSleepPlugged); App.Store.Save(Cfg); Rebuild(_rowIndex); });
        AddRow("Abrir a pasta de dados", "Configurações, notificações e imagens do XenonLauncher.", Glyph(""), () =>
        {
            try
            {
                Directory.CreateDirectory(SettingsStore.DefaultDirectory);
                Process.Start(new ProcessStartInfo(SettingsStore.DefaultDirectory) { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException) { Say("Não consegui abrir a pasta."); }
        });
        AddRow("Limpar o cache de imagens", "Apaga as capas e fundos baixados. Eles voltam ao atualizar a biblioteca.", null, () =>
        {
            try
            {
                if (Directory.Exists(LibraryService.ArtCacheDir)) Directory.Delete(LibraryService.ArtCacheDir, true);
                Say("Cache de imagens limpo.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say("Não consegui limpar o cache agora."); }
        });
        AddRow("Modo Xbox", XboxMode.Active
            ? "O XenonLauncher foi aberto como tela inicial da Experiência de Tela Cheia do Xbox."
            : "Para usar como tela inicial do console: instale com a opção Modo Xbox e escolha XenonLauncher (Modo Xbox) em Configurações do Windows > Jogos > Experiência de tela cheia.",
            Text(XboxMode.Active ? "Ativo" : "Desligado"), null);
        Toggle("Modo de diagnóstico", "Grava o arquivo diagnostico.log na pasta de dados com os momentos em que o launcher travou ou ficou lento (quadros demorados, pausas do coletor de memória e uso de memória). Serve para achar a causa de travadinhas; envie o arquivo se pedirem. Pode deixar desligado.", () => Cfg.Diagnostics, v => { Cfg.Diagnostics = v; DiagLog.Apply(v); });
        BuildUpdateRows();
        var version = typeof(App).Assembly.GetName().Version;
        AddRow("Versão", "XenonLauncher", Text(version is null ? "" : $"{version.Major}.{version.Minor}.{version.Build}"), null);
    }

    private void BuildModeList()
    {
        var current = DisplayModes.Current();
        foreach (var mode in DisplayModes.List())
        {
            var chosen = mode;
            AddRow(mode.ToString(), null, mode == current ? Glyph("\uE73E") : null, () => { _modesOpen = false; TryDisplayMode(chosen); });
        }
        AddRow("Voltar", "Volta para as opções de Sistema.", null, () => { _modesOpen = false; Rebuild(0); });
    }

    /// <summary>Submenu of the "Idioma" row: one row per language (the current one is marked) and a way back.</summary>
    private void BuildLanguageList()
    {
        foreach (var (code, name) in XenonLauncher.Core.Loc.Languages)
        {
            var current = code == XenonLauncher.Core.Loc.Language;
            var chosen = code;
            AddRow(name, null, current ? Glyph("\uE73E") : null, () =>
            {
                _langOpen = false;
                if (chosen == XenonLauncher.Core.Loc.Language) { Rebuild(0); return; }
                LanguageChoice.Apply(chosen);
                ModeSwitch.Reload(this);
            });
        }
        AddRow("Voltar", "Volta para as opções de Geral.", null, () => { _langOpen = false; Rebuild(0); });
    }

    // ---- Interface -------------------------------------------------------------------------------------------------------

    // ---- General / Look / Games -------------------------------------------------------------------------------------------

    /// <summary>Geral: language, how the launcher opens and what the library shows.</summary>
    private void BuildGeneral()
    {
        if (_langOpen) { BuildLanguageList(); return; }
        AddRow("Idioma", "Idioma do XenonLauncher, nos modos tela cheia e desktop. Troca na hora.", Text(XenonLauncher.Core.Loc.NameOf(XenonLauncher.Core.Loc.Language)), () =>
        {
            _langOpen = true;
            Rebuild(Array.FindIndex(XenonLauncher.Core.Loc.Languages, l => l.Code == XenonLauncher.Core.Loc.Language));
        });
        if (ModeSwitch.Available)
            AddRow("Iniciar no modo", "Como o XenonLauncher abre: em tela cheia, feito para o controle, ou no modo desktop, em janela com listas (F11 alterna na hora).", Text(Cfg.StartMode == "Desktop" ? "Desktop" : "Tela cheia"), () =>
            {
                Cfg.StartMode = Cfg.StartMode == "Desktop" ? "Fullscreen" : "Desktop";
                App.Store.Save(Cfg);
                Rebuild(_rowIndex);
            });
        Toggle("Mostrar jogos não instalados", "Nas abas Steam, Epic e GOG da Biblioteca, mostra também os jogos da conta que ainda não estão neste computador.", () => Cfg.ShowNotInstalled, v => Cfg.ShowNotInstalled = v, () => _ = RefreshNotInstalledAsync());
        AddRow("Ordem da biblioteca", "Como os jogos aparecem ao abrir a Biblioteca.", Text(SortNames[(int)_sort]), () =>
        {
            _sort = (SortMode)(((int)_sort + 1) % SortNames.Length);
            SaveSort();
            Rebuild(_rowIndex);
        });
        if (Cfg.HiddenGames.Count > 0)
            AddRow("Mostrar jogos ocultos", "Traz de volta para a biblioteca os jogos que você ocultou nas opções do jogo.", Text($"{Cfg.HiddenGames.Count} oculto(s)"), () =>
            {
                Cfg.HiddenGames.Clear();
                SaveSort();
                Say("Jogos ocultos de volta à biblioteca.");
                _ = RefreshAsync();
                Rebuild(_rowIndex);
            });
    }

    private static readonly (string Key, string Name)[] MenuPages = { ("Search", "Pesquisar"), ("Store", "Loja"), ("Friends", "Amigos"), ("Achievements", "Conquistas") };
    private static readonly (string Key, string Name)[] LibraryTabs = { ("Recent", "Recentes"), ("Favorites", "Favoritos"), ("Steam", "Steam"), ("Epic", "Epic"), ("GOG", "GOG"), ("Manual", "Manual"), ("Emulator", "Emuladores"), ("Apps", "Apps") };

    private bool PageHidden(string key) => Cfg.HiddenPages.Contains(key);

    private bool TabHidden(string key) => Cfg.HiddenTabs.Contains(key);

    /// <summary>A switch that shows or hides a page of the menu or a tab of the Biblioteca (the pages and tabs LB/RB and LT/RT walk through follow it).</summary>
    private void MenuToggle(string title, string key, List<string> hidden, string? sub = null) =>
        Toggle(title, sub, () => !hidden.Contains(key), v =>
        {
            hidden.Remove(key);
            if (!v) hidden.Add(key);
        }, ApplyMenuVisibility);

    /// <summary>Submenu of the "Ocultar páginas e abas" row: one switch per page of the menu and per tab of the Biblioteca, and a way back.</summary>
    private void BuildHideList()
    {
        foreach (var (key, name) in MenuPages) MenuToggle("Página " + name, key, Cfg.HiddenPages);
        foreach (var (key, name) in LibraryTabs) MenuToggle("Aba " + name, key, Cfg.HiddenTabs);
        AddRow("Voltar", "Volta para as opções de Aparência.", null, () => { _hideOpen = false; Rebuild(0); });
    }

    /// <summary>The hidden pages leave the menu and the hidden tabs leave the Biblioteca.</summary>
    private void ApplyMenuVisibility()
    {
        NavSearch.Visibility = PageHidden("Search") ? Visibility.Collapsed : Visibility.Visible;
        NavStore.Visibility = PageHidden("Store") ? Visibility.Collapsed : Visibility.Visible;
        NavFriends.Visibility = PageHidden("Friends") ? Visibility.Collapsed : Visibility.Visible;
        NavAch.Visibility = PageHidden("Achievements") ? Visibility.Collapsed : Visibility.Visible;
        // a hidden tab that is open: back to Instalados
        if (_tab != "Search" && TabHidden(_tab)) { _tab = "Installed"; if (_page == "Library") ApplyLibraryView(); }
        else ApplyTabVisibility();
    }

    private void ApplyTabVisibility()
    {
        TabRecent.Visibility = TabHidden("Recent") ? Visibility.Collapsed : Visibility.Visible;
        TabFavorites.Visibility = TabHidden("Favorites") ? Visibility.Collapsed : Visibility.Visible;
        TabSteam.Visibility = TabHidden("Steam") ? Visibility.Collapsed : Visibility.Visible;
        TabEpic.Visibility = TabHidden("Epic") ? Visibility.Collapsed : Visibility.Visible;
        TabGog.Visibility = GogTabVisible() && !TabHidden("GOG") ? Visibility.Visible : Visibility.Collapsed;
        TabManual.Visibility = TabHidden("Manual") ? Visibility.Collapsed : Visibility.Visible;
        TabEmu.Visibility = EmuTabVisible() && !TabHidden("Emulator") ? Visibility.Visible : Visibility.Collapsed;
        TabApps.Visibility = TabHidden("Apps") ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Aparência: size, clock, hints, sounds and colours.</summary>
    private void BuildLook()
    {
        if (_hideOpen) { BuildHideList(); return; }
        AddRow("Visual da tela inicial", "Clássico: título grande sobre a arte do jogo. Estante: abas no topo, o jogo em foco com uma ficha (conquistas, tempo de jogo) e uma prateleira de capas 600x900 em que a do jogo em foco cresce. Console: abas no topo, prateleira de jogos e cards. Galeria: carrossel de capas; o jogo em foco troca a capa pelo wallpaper. Troca na hora.", Text(HomeLookName(Cfg.HomeLook)), () =>
        {
            Cfg.HomeLook = HomeLooks[(Array.IndexOf(HomeLooks, Cfg.HomeLook) + 1) % HomeLooks.Length];
            App.Store.Save(Cfg);
            ApplyHomeStyle();
            Rebuild(_rowIndex);
            if (Cfg.HomeLook is "Carousel" or "Shelf") _ = DownloadArtAsync(_all.Select(c => c.Game).ToList(), new List<Game>()); // the tall (600x900) covers of the Galeria and the Estante
        });
        AddRow("Escala da interface", "Tamanho de textos, menus e cards: 100% para monitores pequenos, 200% para TV. ◀ ▶ ajusta.", Text(Cfg.UiScale + "%"), () => StepUiScale(Cfg.UiScale >= 200 ? -100 : 10));
        ((Button)SetRows.Children[^1]).Tag = "uiscale";
        AddRow("Cor de destaque", "A cor dos botões, do foco e dos brilhos. O azul é o padrão.", AccentSwatch(), () =>
        {
            Cfg.AccentColor = AccentTheme.Next(Cfg.AccentColor);
            App.Store.Save(Cfg);
            ApplyAccent();
            Rebuild(_rowIndex);
        });
        var hiddenCount = Cfg.HiddenPages.Count + Cfg.HiddenTabs.Count;
        AddRow("Ocultar páginas e abas", "Escolha o que sai do menu e da Biblioteca. LB/RB e LT/RT pulam o que estiver escondido.",
            Text(hiddenCount == 0 ? "Nenhuma" : hiddenCount + " " + XenonLauncher.Core.AppTexts.T(hiddenCount == 1 ? "oculta" : "ocultas")), () => { _hideOpen = true; Rebuild(0); });
        Toggle("Efeitos de navegação", "O anel de foco desliza de capa em capa e as páginas entram pelo lado de onde você vem. Desligue se o launcher ficar pesado no seu PC.", () => Cfg.NavEffects, v => Cfg.NavEffects = v, () => { _glide.Smooth = Cfg.NavEffects; });
        Toggle("Mostrar o relógio", "Horário no canto superior direito.", () => Cfg.ShowClock, v => Cfg.ShowClock = v, ApplyLook);
        if (Cfg.ShowClock)
            Toggle("Relógio de 12 horas", "Mostra o horário como 3:20 PM em vez de 15:20.", () => Cfg.Clock12Hour, v => Cfg.Clock12Hour = v, UpdateClock);
        Toggle("Mostrar as dicas dos botões", "Os botões do controle no canto inferior direito.", () => Cfg.ShowHints, v => Cfg.ShowHints = v, ShowHints);
        Toggle("Sons de navegação", "Um clique leve ao mover o foco e outro ao confirmar.", () => Cfg.UiSounds, v => Cfg.UiSounds = v, ApplyLook);
        if (Cfg.UiSounds)
            AddRow("Volume dos sons", "Altura dos cliques da interface.", Text($"{(int)Math.Round(Cfg.UiVolume * 100)}%"), () =>
            {
                Cfg.UiVolume = Cfg.UiVolume >= 0.99 ? 0.25 : Math.Round(Cfg.UiVolume + 0.25, 2);
                App.Store.Save(Cfg);
                ApplyLook();
                Rebuild(_rowIndex);
            });
    }

    /// <summary>Jogos: the menu over the game, Quick Resume and the performance overlay.</summary>
    private void BuildGames()
    {
        Toggle("Menu dentro do jogo", "Com um jogo aberto, o atalho abaixo pausa o jogo, sem som, e abre o menu do XenonLauncher. Funciona também no Modo Xbox.", () => Cfg.InGameMenu, v => Cfg.InGameMenu = v);
        if (Cfg.InGameMenu)
            AddRow("Atalho do menu", "Select + Start: aperte os dois juntos. Botão Xbox (Guide/Home): um toque, só em controles Xbox. Se o Windows abrir a Barra de Jogos, desligue \"Abrir a Barra de Jogos do Xbox usando este botão\" em Configurações do Windows > Jogos.", Text(Cfg.InGameMenuShortcut == "Guide" ? "Botão Xbox" : "Select + Start"), () =>
            {
                Cfg.InGameMenuShortcut = Cfg.InGameMenuShortcut == "Guide" ? "SelectStart" : "Guide";
                _pad.GuideShortcut = Cfg.InGameMenuShortcut == "Guide";
                App.Store.Save(Cfg);
                Rebuild(_rowIndex);
            });
        Toggle("Quick Resume", "Ao voltar ao launcher, o jogo aberto é pausado (congelado e sem som) e fica em Jogos abertos até você continuar.", () => Cfg.QuickResume, v => Cfg.QuickResume = v);
        if (Cfg.QuickResume)
        {
            if (!NewLook) // Estante, Console and Galeria always show the open games at the start of Recentes
            AddRow("Onde ficam os jogos abertos", "Faixa própria acima de Recentes, ou no começo da linha de Recentes.", Text(Cfg.QuickResumePlace == "Row" ? "Em Recentes" : "Faixa própria"), () =>
            {
                Cfg.QuickResumePlace = Cfg.QuickResumePlace == "Row" ? "Strip" : "Row";
                App.Store.Save(Cfg);
                _shelfSig = "\u0000"; RefreshOpenShelf();
                Rebuild(_rowIndex);
            });
            AddRow("Memória reservada", "Memória livre mantida para o próximo jogo. Abaixo disso, o jogo pausado mais antigo é fechado. Mais reserva = menos jogos pausados.", Text(Cfg.QuickResumeReserveGb + " GB"), () =>
            {
                var steps = new[] { 4, 6, 8, 10, 12, 16, 24 };
                Cfg.QuickResumeReserveGb = steps.FirstOrDefault(v => v > Cfg.QuickResumeReserveGb, steps[0]);
                App.Store.Save(Cfg);
                Rebuild(_rowIndex);
            });
        }
        Toggle("Pausar jogos ao dormir", "Antes do PC dormir, os jogos abertos são pausados e liberam a memória; eles continuam em Jogos abertos ao acordar.", () => Cfg.SleepFreeze, v => Cfg.SleepFreeze = v);
        AddRow("Overlay de desempenho", "Mostra FPS, CPU, GPU e memória por cima do jogo: Mínimo (só FPS), Em linha, Compacto e Completo.", Text(NameOf(OverlayStyles, Cfg.OverlayStyle)), () =>
        {
            Cfg.OverlayStyle = Next(OverlayStyles, Cfg.OverlayStyle);
            App.Store.Save(Cfg); UpdatePerfOverlay(); Rebuild(_rowIndex);
        });
        if (Cfg.OverlayStyle != "off")
        {
            AddRow("Posição do overlay", null, Text(NameOf(OverlayPositions, Cfg.OverlayPos)), () => { Cfg.OverlayPos = Next(OverlayPositions, Cfg.OverlayPos); App.Store.Save(Cfg); UpdatePerfOverlay(); Rebuild(_rowIndex); });
            AddRow("Tamanho do overlay", null, Text(NameOf(OverlaySizes, Cfg.OverlaySize)), () => { Cfg.OverlaySize = Next(OverlaySizes, Cfg.OverlaySize); App.Store.Save(Cfg); UpdatePerfOverlay(); Rebuild(_rowIndex); });
            AddRow("Contador de FPS", "Ler o FPS do jogo precisa de uma permissão do Windows, dada uma vez (pede administrador). Depois, entre no Windows de novo.",
                Text(PerfSampler.FpsStatus switch { "ok" => "Pronto", "signin" => "Entre no Windows de novo", _ => "Configurar" }), async () =>
                {
                    if (PerfSampler.FpsStatus != "setup") return;
                    Say(await PerfSampler.SetupAsync() ? "Pronto. Saia da sua conta do Windows e entre de novo para o FPS aparecer." : "A permissão não foi dada.");
                    Rebuild(_rowIndex);
                });
        }
        Toggle("Pop-ups de conquista", "Quando você desbloqueia uma conquista num jogo da Steam, da Epic ou emulado (RetroAchievements), um aviso com a imagem, o nome e a descrição aparece por cima do jogo.", () => Cfg.AchievementPopups, v => Cfg.AchievementPopups = v);
        if (Cfg.AchievementPopups)
        {
            AddRow("Posição do pop-up", null, Text(NameOf(PopupPositions, Cfg.AchievementPopupPos)), () => { Cfg.AchievementPopupPos = Next(PopupPositions, Cfg.AchievementPopupPos); App.Store.Save(Cfg); Rebuild(_rowIndex); });
            AddRow("Testar o pop-up", "Mostra agora como o aviso fica.", null, TestAchievementPopup);
        }
    }

    // ---- Integrations ----------------------------------------------------------------------------------------------------

    private UIElement PasteLabel() => Glyph("\uE77F");

    private static string? ReadClipboard()
    {
        try { return Clipboard.ContainsText() ? Clipboard.GetText().Trim() : null; }
        catch (System.Runtime.InteropServices.COMException) { return null; } // another program holds the clipboard
    }

    private void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { Say("Não consegui abrir o navegador."); }
    }

    // ---- Epic and GOG sign-in ------------------------------------------------------------------------------------------

    private bool _epicBrowser, _gogBrowser;

    private async Task EpicLoginAsync()
    {
        var window = new EpicLoginWindow { Owner = this };
        window.ShowDialog();
        if (window.Code is { } code) { await SignInEpicAsync(code); return; }
        if (!window.Failed) return; // the player closed the window
        _epicBrowser = true;
        Say("Não deu para abrir o login aqui dentro; abri no navegador.");
        OpenUrl(EpicAccountClient.LoginUrl);
        Rebuild(_rowIndex);
    }

    private async Task GogLoginAsync()
    {
        var window = new GogLoginWindow { Owner = this };
        window.ShowDialog();
        if (window.Code is { } code) { await SignInGogAsync(code); return; }
        if (!window.Failed) return;
        _gogBrowser = true;
        Say("Não deu para abrir o login aqui dentro; abri no navegador.");
        OpenUrl(GogAccountClient.LoginUrl);
        Rebuild(_rowIndex);
    }

    private async Task SignInEpicAsync(string? code)
    {
        if (code is null) { Say("Não achei o código da Epic. Copie a página de login inteira (Ctrl+A, Ctrl+C)."); return; }
        Say("Entrando na Epic…");
        try
        {
            var client = new EpicAccountClient(LibraryService.Web);
            var tokens = await client.SignInAsync(code);
            Cfg.EpicTokens = tokens.ToJson();
            Cfg.EpicAccountName = await client.GetDisplayNameAsync(tokens);
            App.Store.Save(Cfg);
            _epicBrowser = false;
            _notes.Add("Epic conectada", $"Conta {Cfg.EpicAccountName ?? "da Epic"} conectada.", "");
            UpdateBell();
            await SyncEpicAsync();
        }
        catch (Exception ex) when (ex is EpicSignInException or HttpRequestException or TaskCanceledException) { Say(ex.Message); }
        if (_section == "Integrations") Rebuild(_rowIndex);
    }

    private async Task SyncEpicAsync()
    {
        if (EpicTokens.FromJson(Cfg.EpicTokens) is not { IsValid: true } tokens) return;
        Say("Sincronizando a biblioteca da Epic…");
        try
        {
            var client = new EpicAccountClient(LibraryService.Web);
            var fresh = await client.EnsureFreshAsync(tokens);
            if (!ReferenceEquals(fresh, tokens)) Cfg.EpicTokens = fresh.ToJson();
            var skipped = new HashSet<string>(Cfg.EpicSkipped, StringComparer.OrdinalIgnoreCase);
            Cfg.EpicLibrary = await client.ReadLibraryAsync(fresh, Cfg.EpicLibrary, skipped);
            Cfg.EpicSkipped = skipped.ToList();
            Cfg.EpicSyncedAt = DateTimeOffset.Now;
            App.Store.Save(Cfg);
            Say($"Epic: {Cfg.EpicLibrary.Count} jogos na conta.");
        }
        catch (Exception ex) when (ex is EpicSignInException or HttpRequestException or TaskCanceledException) { Say(ex.Message); }
        if (_section == "Integrations") Rebuild(_rowIndex);
    }

    private async Task SignInGogAsync(string? code)
    {
        if (code is null) { Say("Não achei o código da GOG. Copie o endereço da página final (Ctrl+L, Ctrl+C)."); return; }
        Say("Entrando na GOG…");
        try
        {
            var client = new GogAccountClient(LibraryService.Web);
            var tokens = await client.SignInAsync(code);
            Cfg.GogTokens = tokens.ToJson();
            Cfg.GogAccountName = await client.GetUserNameAsync(tokens);
            App.Store.Save(Cfg);
            _gogBrowser = false;
            _notes.Add("GOG conectada", $"Conta {Cfg.GogAccountName ?? "da GOG"} conectada.", "");
            UpdateBell();
            await SyncGogAsync();
        }
        catch (Exception ex) when (ex is GogSignInException or HttpRequestException or TaskCanceledException) { Say(ex.Message); }
        if (_section == "Integrations") Rebuild(_rowIndex);
    }

    private async Task SyncGogAsync()
    {
        if (GogTokens.FromJson(Cfg.GogTokens) is not { IsValid: true } tokens) return;
        Say("Sincronizando a biblioteca da GOG…");
        try
        {
            var client = new GogAccountClient(LibraryService.Web);
            var fresh = await client.EnsureFreshAsync(tokens);
            if (!ReferenceEquals(fresh, tokens)) Cfg.GogTokens = fresh.ToJson();
            Cfg.GogLibrary = await client.ReadLibraryAsync(fresh);
            Cfg.GogSyncedAt = DateTimeOffset.Now;
            App.Store.Save(Cfg);
            Say($"GOG: {Cfg.GogLibrary.Count} jogos na conta.");
        }
        catch (Exception ex) when (ex is GogSignInException or HttpRequestException or TaskCanceledException) { Say(ex.Message); }
        if (_section == "Integrations") Rebuild(_rowIndex);
    }
}
