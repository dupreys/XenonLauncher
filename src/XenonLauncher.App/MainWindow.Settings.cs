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
        if (sender is ToggleButton { Tag: string tag } && tag != _section) SelectSection(tag);
    }

    private void SelectSection(string tag)
    {
        _section = tag;
        _langOpen = false;
        _hideOpen = false;
        _emuView = null;
        _modesOpen = false;
        _storageDrive = null;
        SecGeneral.IsChecked = tag == "General";
        SecLook.IsChecked = tag == "Look";
        SecGames.IsChecked = tag == "Games";
        SecEmu.IsChecked = tag == "Emulators";
        SecIntegrations.IsChecked = tag == "Integrations";
        SecSystem.IsChecked = tag == "System";
        SetTitle.Text = tag switch { "General" => "Geral", "Look" => "Aparência", "Games" => "Jogos", "Emulators" => "Emuladores", "Integrations" => "Contas", _ => "Sistema" };
        SetScroll.ScrollToTop();
        BuildRows();
    }

    private void FocusRow(int index)
    {
        if (SetRows.Children.Count == 0) return;
        var row = SetRows.Children[Math.Clamp(index, 0, SetRows.Children.Count - 1)] as UIElement;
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
        switch (_section)
        {
            case "General": BuildGeneral(); break;
            case "Look": BuildLook(); break;
            case "Games": BuildGames(); break;
            case "Emulators": BuildEmulators(); break;
            case "Integrations": BuildIntegrations(); break;
            default: BuildSystem(); break;
        }
        Translator.Refresh(SetRows); // at once, so no text shows in Portuguese first
    }

    /// <summary>One row: title, optional second line, something on the right, and what a press does.</summary>
    private void AddRow(string title, string? sub, UIElement? right, Action? click)
    {
        var index = SetRows.Children.Count;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(new TextBlock { Text = XenonLauncher.Core.AppTexts.T(title), FontSize = 26, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        if (!string.IsNullOrEmpty(sub))
            texts.Children.Add(new TextBlock { Text = XenonLauncher.Core.AppTexts.T(sub), FontSize = 19, Foreground = (Brush)FindResource("TextMuted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        grid.Children.Add(texts);
        if (right is not null)
        {
            Grid.SetColumn((FrameworkElement)right, 1);
            ((FrameworkElement)right).Margin = new Thickness(24, 0, 4, 0);
            ((FrameworkElement)right).VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(right);
        }

        var button = new Button { Style = (Style)FindResource("SettingRow"), Content = grid, Focusable = click is not null || true };
        button.Click += (_, _) => { _rowIndex = index; click?.Invoke(); };
        button.GotKeyboardFocus += (_, _) =>
        {
            // keep the focused row inside the visible part of the list
            button.BringIntoView();
        };
        SetRows.Children.Add(button);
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
    }

    // ---- System ---------------------------------------------------------------------------------------------------------

    private void BuildSystem()
    {
        if (_modesOpen) { BuildModeList(); return; }
        if (_storageDrive is not null) { BuildStorageDrive(); return; }
        if (DisplayModes.List().Count > 1)
            AddRow("Resolução da tela", "Muda a resolução e a taxa de atualização do monitor principal. Você tem 15 segundos para confirmar; sem resposta, volta ao que era.", Text(DisplayModes.Current()?.ToString() ?? ""), () =>
            {
                _modesOpen = true;
                var all = DisplayModes.List();
                Rebuild(Math.Max(0, all.FindIndex(m => m == DisplayModes.Current())));
            });
        BuildStorageRows();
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
    private static readonly (string Key, string Name)[] LibraryTabs = { ("Recent", "Recentes"), ("Favorites", "Favoritos"), ("Steam", "Steam"), ("Epic", "Epic"), ("GOG", "GOG"), ("Manual", "Manual"), ("Emulator", "Emulados"), ("Apps", "Apps") };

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
        Toggle("Pop-ups de conquista", "Quando você desbloqueia uma conquista num jogo da Steam ou da Epic, um aviso com a imagem, o nome e a descrição aparece por cima do jogo.", () => Cfg.AchievementPopups, v => Cfg.AchievementPopups = v);
        if (Cfg.AchievementPopups)
        {
            AddRow("Posição do pop-up", null, Text(NameOf(PopupPositions, Cfg.AchievementPopupPos)), () => { Cfg.AchievementPopupPos = Next(PopupPositions, Cfg.AchievementPopupPos); App.Store.Save(Cfg); Rebuild(_rowIndex); });
            AddRow("Testar o pop-up", "Mostra agora como o aviso fica.", null, TestAchievementPopup);
        }
    }

    // ---- Integrations ----------------------------------------------------------------------------------------------------

    private void BuildIntegrations()
    {
        // Steam
        AddRow("Steam", "Conta detectada no cliente Steam deste computador.", Text(_profile.SteamId is null ? "Não encontrada" : _profile.Name), null);
        KeyRows("Chave da API da Steam", "Opcional: melhora a lista de jogos da Steam.", "https://steamcommunity.com/dev/apikey",
            () => Cfg.SteamWebApiKey, v => Cfg.SteamWebApiKey = v);

        // SteamGridDB
        KeyRows("Chave do SteamGridDB", "Capas melhores para Epic, GOG e jogos adicionados, e wallpapers 3840x1240 para todos os jogos.",
            "https://www.steamgriddb.com/profile/preferences/api", () => Cfg.SteamGridDbApiKey, v =>
            {
                Cfg.SteamGridDbApiKey = v;
                if (v is not null) _ = RefreshAsync(); // new key: look for the covers right away
            });

        // Epic
        var epicOn = EpicTokens.FromJson(Cfg.EpicTokens) is { IsValid: true };
        if (epicOn)
        {
            var count = Cfg.EpicLibrary.Count;
            AddRow("Epic Games", "Conta conectada. Aperte A para sincronizar a biblioteca.", Text($"{Cfg.EpicAccountName ?? "Conectada"} · {count} jogos"), () => _ = SyncEpicAsync());
            AddRow("Desconectar da Epic", null, null, () =>
            {
                Cfg.EpicTokens = null; Cfg.EpicAccountName = null; Cfg.EpicLibrary = new(); Cfg.EpicSyncedAt = null;
                App.Store.Save(Cfg);
                Say("Epic desconectada.");
                Rebuild(_rowIndex);
            });
        }
        else
        {
            AddRow("Entrar na Epic Games", "Login numa janela do launcher, com teclado para o controle. Sua senha nunca passa pelo launcher.", Glyph("\uE72A"), () => _ = EpicLoginAsync());
            if (_epicBrowser)
                AddRow("Colar o código da Epic", "Login aberto no navegador: copie a página inteira (Ctrl+A, Ctrl+C) e aperte aqui.", Glyph("\uE77F"), () => _ = SignInEpicAsync(EpicAccountClient.ExtractAuthCode(ReadClipboard())));
        }

        // GOG
        var gogOn = GogTokens.FromJson(Cfg.GogTokens) is { IsValid: true };
        if (gogOn)
        {
            AddRow("GOG", "Conta conectada. Aperte A para sincronizar a biblioteca.", Text($"{Cfg.GogAccountName ?? "Conectada"} · {Cfg.GogLibrary.Count} jogos"), () => _ = SyncGogAsync());
            AddRow("Desconectar da GOG", null, null, () =>
            {
                Cfg.GogTokens = null; Cfg.GogAccountName = null; Cfg.GogLibrary = new(); Cfg.GogSyncedAt = null;
                App.Store.Save(Cfg);
                Say("GOG desconectada.");
                Rebuild(_rowIndex);
            });
        }
        else
        {
            AddRow("Entrar na GOG", "Login numa janela do launcher, com teclado para o controle. Sua senha nunca passa pelo launcher.", Glyph("\uE72A"), () => _ = GogLoginAsync());
            if (_gogBrowser)
                AddRow("Colar o endereço da GOG", "Login aberto no navegador: ao terminar, copie o endereço da página (Ctrl+L, Ctrl+C) e aperte aqui.", Glyph("\uE77F"), () => _ = SignInGogAsync(GogAccountClient.ExtractAuthCode(ReadClipboard())));
        }
    }

    /// <summary>An API key in two rows: the key itself (A pastes the copied key; shows what is saved) and a link to the site that makes it. A third row removes it.</summary>
    private void KeyRows(string title, string help, string url, Func<string?> get, Action<string?> set)
    {
        var key = get();
        var masked = string.IsNullOrEmpty(key) ? null : "••••" + key[^Math.Min(4, key.Length)..];
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(new TextBlock { Text = masked ?? "Não definida", FontSize = 22, Foreground = (Brush)FindResource("TextSoft"), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center });
        right.Children.Add(PasteLabel());
        AddRow(title, help + (masked is null ? " Copie a chave e aperte A para colar." : " Salva neste computador; aperte A para colar outra."), right, () =>
        {
            var pasted = ReadClipboard();
            if (pasted is null || !Regex.IsMatch(pasted, "^[A-Za-z0-9]{16,64}$")) { Say("Não achei uma chave copiada. Copie só a chave, sem espaços."); return; }
            set(pasted);
            App.Store.Save(Cfg);
            Say("Chave colada e salva.");
            Rebuild(_rowIndex);
        });
        AddRow("Abrir o site da chave", url.Replace("https://", ""), Glyph("\uE8A7"), () => OpenUrl(url));
        if (masked is not null)
            AddRow("Remover a chave", null, null, () => { set(null); App.Store.Save(Cfg); Say("Chave removida."); Rebuild(_rowIndex); });
    }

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
