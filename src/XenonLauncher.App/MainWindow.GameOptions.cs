using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using XenonLauncher.Core;
using XenonLauncher.Core.Emulation;
using XenonLauncher.Core.Epic;
using XenonLauncher.Core.GameAchievements;
using XenonLauncher.Core.Settings;

namespace XenonLauncher.App;

// The gear next to Play: edit the name, change the cover and the wallpaper (SteamGridDB), see the achievements, hide the game.
// What the user picks is saved as an override of that game: the store's own data is never touched.
public partial class MainWindow
{
    private CancellationTokenSource? _gpCts;
    private bool _gpHideArmed;
    private DispatcherTimer? _gpHideTimer;
    private readonly Dictionary<string, int?> _gridGameIds = new();
    private readonly Dictionary<string, (DateTime At, AchievementSet Set)> _achCache = new();

    private void OnGameOptionsClick(object sender, RoutedEventArgs e) => OpenGameOptions();

    private void OpenGameOptions()
    {
        if (_detail is not { } card) return;
        GpTitle.Text = "Opções · " + card.Name;
        ShowGpMode("hint");
        GpMenuHideText.Text = "Ocultar jogo";
        UpdateQrText();
        _gpHideArmed = false;
        GpMenuReset.Visibility = App.Settings.GameOverrides.TryGetValue(card.Key, out var o) && (o.CoverPath is not null || o.BackdropPath is not null || o.LogoPath is not null)
            ? Visibility.Visible : Visibility.Collapsed;
        GameOptions.Visibility = Visibility.Visible;
        Dispatcher.BeginInvoke(new Action(() => GpMenuName.Focus()), DispatcherPriority.Loaded);
    }

    private void CloseGameOptions()
    {
        _gpCts?.Cancel();
        _gpHideArmed = false;
        _gpHideTimer?.Stop();
        VirtualKeyboardHide();
        GameOptions.Visibility = Visibility.Collapsed;
        DetailSettings.Focus();
    }

    private static void VirtualKeyboardHide() { }

    private void ShowGpMode(string mode)
    {
        _gpCts?.Cancel();
        GpHint.Visibility = mode == "hint" ? Visibility.Visible : Visibility.Collapsed;
        GpNamePanel.Visibility = mode == "name" ? Visibility.Visible : Visibility.Collapsed;
        GpArtPanel.Visibility = mode == "art" ? Visibility.Visible : Visibility.Collapsed;
        if (mode != "art") GpArtResults.Children.Clear();
    }

    // ---- Quick Resume per game ---------------------------------------------------------------------------------------

    private void UpdateQrText()
    {
        if (_detail is not { } card) return;
        GpMenuQrText.Text = App.Settings.NoSuspend.Contains(card.Key) ? "Quick Resume: desligado" : "Quick Resume: ligado";
    }

    private void UpdateEmuChoice()
    {
        if (_detail is not { } card) return;
        var applies = GameEmulatorChoice.Applies(card.Game);
        GpEmuSection.Visibility = applies ? Visibility.Visible : Visibility.Collapsed;
        if (applies) GpEmuText.Text = AppTexts.T("Emulador") + ": " + AppTexts.T(GameEmulatorChoice.CurrentLabel(card.Game));
    }

    private async void UpdatePs2Choice()
    {
        if (_detail is not { } card) return;
        if (Ps2GameChoice.Info(card.Game) is not { Any: true } && await Ps2GameChoice.EnsurePatchesAsync(card.Game) && ReferenceEquals(_detail, card))
            Say(AppTexts.T("Patches do PCSX2 atualizados."));
        if (_detail is not { } now || !ReferenceEquals(now, card)) return;
        var info = Ps2GameChoice.Info(card.Game);
        var show = info is { Any: true };
        GpPs2Section.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show || info is null) return;
        GpPs2WideText.Text = Ps2GameChoice.Label(info, true);
        GpPs2FpsText.Text = Ps2GameChoice.Label(info, false);
    }

    private void UpdateTweaks()
    {
        GpTweakList.Children.Clear();
        if (_detail is not { } card || card.Game.Source != "Emulator") { GpTweakSection.Visibility = Visibility.Collapsed; return; }
        var tweaks = GameTweaks.For(card.Game.Platform, card.Game.RomPath, card.Game.ExecutablePath);
        GpTweakSection.Visibility = tweaks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var tweak in tweaks.Take(8))
        {
            var t = tweak;
            var text = new TextBlock { FontSize = 22, Margin = new Thickness(10, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            void Show() => text.Text = AppTexts.T(t.Title) + ": " + AppTexts.T(t.Value());
            Show();
            var button = new Button { Style = (Style)FindResource("ToolButton"), Height = 64, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Content = text };
            button.Click += (_, _) =>
            {
                if (!t.Step()) { Say(AppTexts.T("Feche o emulador antes de mudar isso.")); return; }
                Show();
            };
            GpTweakList.Children.Add(button);
        }
    }

    private void OnGpPs2Wide(object sender, RoutedEventArgs e) => TogglePs2(true);

    private void OnGpPs2Fps(object sender, RoutedEventArgs e) => TogglePs2(false);

    private void TogglePs2(bool widescreen)
    {
        if (_detail is not { } card || Ps2GameChoice.Info(card.Game) is not { } info) return;
        Say(Ps2GameChoice.Toggle(info, widescreen));
        UpdatePs2Choice();
    }

    private void OnGpEmulator(object sender, RoutedEventArgs e)
    {
        if (_detail is not { } card) return;
        var label = GameEmulatorChoice.Next(card.Game);
        UpdateEmuChoice();
        RefreshEmulatorGamesSoon(); // the games are read again so the new emulator is used
        Say(AppTexts.T("Este jogo abre com:") + " " + AppTexts.T(label));
    }

    private void OnGpQuickResume(object sender, RoutedEventArgs e)
    {
        if (_detail is not { } card) return;
        var list = App.Settings.NoSuspend;
        if (!list.Remove(card.Key)) list.Add(card.Key);
        App.Store.Save(App.Settings);
        UpdateQrText();
        Say(list.Contains(card.Key) ? "Este jogo não será mais pausado: só fica sem som quando o launcher está na frente." : "Este jogo volta a ser pausado pelo Quick Resume.");
    }

    // ---- Launch options ---------------------------------------------------------------------------------------------

    private void FillLaunchOptions(GameCard card)
    {
        GpLaunchBox.Text = App.Settings.LaunchOptions.GetValueOrDefault(card.Key) ?? "";
        GpLaunchHint.Text = card.Game.Source == "Epic" && !(Legendary.IsDownloaded && Legendary.IsInstalledByLegendary(card.Game.Id))
            ? "Na Epic, as opções só valem para jogos instalados pelo Xenon."
            : "Argumentos extras ao abrir o jogo, por exemplo -windowed -novid.";
    }

    private void OnGpLaunchSave(object sender, RoutedEventArgs e)
    {
        if (_detail is not { } card) return;
        var value = new string(GpLaunchBox.Text.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (value.Length == 0) App.Settings.LaunchOptions.Remove(card.Key); else App.Settings.LaunchOptions[card.Key] = value;
        App.Store.Save(App.Settings);
        Say(value.Length == 0 ? "Opções de inicialização removidas." : "Opções de inicialização salvas.");
    }

    private void OnGpLaunchClear(object sender, RoutedEventArgs e)
    {
        GpLaunchBox.Text = "";
        OnGpLaunchSave(sender, e);
    }

    // ---- Name ---------------------------------------------------------------------------------------------------------

    private void OnGpName(object sender, RoutedEventArgs e)
    {
        if (_detail is not { } card) return;
        ShowGpMode("name");
        GpNameBox.Text = card.Name;
        FillLaunchOptions(card);
        UpdateQrText();
        UpdateEmuChoice();
        UpdatePs2Choice();
        UpdateTweaks();
        GpNameBox.Focus();
        GpNameBox.SelectAll();
    }

    private async void OnGpNameSave(object sender, RoutedEventArgs e)
    {
        if (_detail is not { } card) return;
        var store = card.Game.OriginalName ?? card.Game.Name;
        var name = GameOverrides.NormalizeName(GpNameBox.Text, store);
        await EditOverrideAsync(card.Key, o => o.Name = name);
        Say(name is null ? "Nome original restaurado." : "Nome atualizado.");
    }

    private async void OnGpNameReset(object sender, RoutedEventArgs e)
    {
        if (_detail is not { } card) return;
        await EditOverrideAsync(card.Key, o => o.Name = null);
        GpNameBox.Text = _detail?.Name ?? "";
        Say("Nome original restaurado.");
    }

    // ---- Cover and wallpaper (SteamGridDB) --------------------------------------------------------------------------

    private void OnGpCover(object sender, RoutedEventArgs e) => _ = LoadArtChoicesAsync(ArtKind.Cover);

    private void OnGpLogo(object sender, RoutedEventArgs e) => _ = LoadArtChoicesAsync(ArtKind.Logo);

    private void OnGpWall(object sender, RoutedEventArgs e) => _ = LoadArtChoicesAsync(ArtKind.Background);

    private async Task LoadArtChoicesAsync(ArtKind kind)
    {
        if (_detail is not { } card) return;
        ShowGpMode("art");
        var cts = _gpCts = new CancellationTokenSource();
        var what = kind == ArtKind.Cover ? "capas" : kind == ArtKind.Logo ? "logos" : "wallpapers";

        if (App.Settings.SteamGridDbApiKey is not { Length: > 0 } apiKey)
        {
            GpArtStatus.Text = "Para escolher " + what + " do SteamGridDB, cadastre a sua chave gratuita em Perfil > Configurações > Integrações.";
            return;
        }

        GpArtStatus.Text = "Buscando no SteamGridDB…";
        try
        {
            // every SteamGridDB game that may be this one is asked until one has this kind of picture (searched by the edited name and the original one)
            var (gameId, images) = await SteamGridDb.FirstWithImagesAsync(LibraryService.Web, apiKey, card.Game, (id, token) =>
                kind == ArtKind.Background ? SteamGridDb.GetWideHeroesAsync(LibraryService.Web, apiKey, id, token)
                : kind == ArtKind.Cover ? SteamGridDb.GetSquareCoversAsync(LibraryService.Web, apiKey, id, token)
                : SteamGridDb.GetImagesAsync(LibraryService.Web, apiKey, id, kind, token), cts.Token);
            if (cts.IsCancellationRequested) return;
            if (gameId is null) { GpArtStatus.Text = "Este jogo não foi encontrado no SteamGridDB."; return; }
            GpArtStatus.Text = images.Count == 0 ? (kind == ArtKind.Background ? "Nenhum wallpaper no SteamGridDB para este jogo." : kind == ArtKind.Cover ? "Nenhuma capa quadrada no SteamGridDB para este jogo." : $"Nenhum item de {what} no SteamGridDB para este jogo.") : $"{images.Count} {what} · escolha uma para usar";
            GpArtResults.Children.Clear();
            Button? first = null;
            foreach (var image in images.Take(60))
            {
                var tile = MakeArtTile(image, kind);
                first ??= tile;
                GpArtResults.Children.Add(tile);
            }
            first?.Focus();
        }
        catch (UnauthorizedAccessException) { GpArtStatus.Text = "O SteamGridDB recusou a chave. Confira em Configurações > Integrações."; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            if (!cts.IsCancellationRequested) GpArtStatus.Text = "Não foi possível acessar o SteamGridDB. Verifique a internet.";
        }
    }

    private Button MakeArtTile(ArtImage art, ArtKind kind)
    {
        var (w, h) = kind == ArtKind.Cover ? (190.0, 190.0) : kind == ArtKind.Logo ? (300.0, 130.0) : (360.0, 118.0);
        var image = new Image { Stretch = kind == ArtKind.Logo ? Stretch.Uniform : Stretch.UniformToFill };
        var holder = new Grid { Width = w, Height = h };
        if (kind == ArtKind.Logo) holder.Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x1E, 0x26));
        holder.Children.Add(image);
        holder.Clip = new RectangleGeometry(new Rect(0, 0, w, h), 7, 7);
        var button = new Button { Style = (Style)FindResource("PickTile"), Content = holder, ToolTip = art.Width > 0 ? $"{art.Width} × {art.Height}" : null };
        button.Click += async (_, _) => await ApplyArtAsync(art, kind);
        _ = SetThumbAsync(image, art.ThumbUrl, kind == ArtKind.Cover ? 340 : kind == ArtKind.Logo ? 600 : 720);
        return button;
    }

    private static async Task SetThumbAsync(Image target, string url, int width)
    {
        try
        {
            var bytes = await LibraryService.Web.GetByteArrayAsync(url);
            var bitmap = await Task.Run<ImageSource?>(() =>
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.StreamSource = new MemoryStream(bytes);
                b.DecodePixelWidth = width;
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.EndInit();
                b.Freeze();
                return b;
            });
            target.Source = bitmap;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or NotSupportedException or IOException or InvalidOperationException) { }
    }

    private async Task ApplyArtAsync(ArtImage art, ArtKind kind)
    {
        if (_detail is not { } card) return;
        var key = card.Key;
        GpArtStatus.Text = "Baixando…";

        var extension = Path.GetExtension(new Uri(art.Url).AbsolutePath);
        if (extension.Length is 0 or > 5) extension = ".png";
        var safe = string.Concat(key.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
        var folder = Path.Combine(SettingsStore.DefaultDirectory, "games");
        var destination = Path.Combine(folder, $"{safe}_{kind.ToString().ToLowerInvariant()}_{DateTime.UtcNow.Ticks}{extension}");
        try
        {
            var bytes = await LibraryService.DownloadHttp.GetByteArrayAsync(art.Url);
            Directory.CreateDirectory(folder);
            await File.WriteAllBytesAsync(destination, bytes);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            GpArtStatus.Text = "O download falhou. Tente outra imagem.";
            return;
        }
        if (await ImageLoader.LoadAsync(destination, 64) is null)
        {
            DeleteQuietly(destination);
            GpArtStatus.Text = "Esse formato de imagem não é suportado. Tente outra.";
            return;
        }

        string? old = null;
        if (App.Settings.GameOverrides.TryGetValue(key, out var current)) old = kind == ArtKind.Cover ? current.CoverPath : kind == ArtKind.Logo ? current.LogoPath : current.BackdropPath;
        await EditOverrideAsync(key, o => { if (kind == ArtKind.Cover) o.CoverPath = destination; else if (kind == ArtKind.Logo) o.LogoPath = destination; else o.BackdropPath = destination; });
        DeleteQuietly(old);
        GpMenuReset.Visibility = Visibility.Visible;
        GpArtStatus.Text = (kind == ArtKind.Cover ? "Capa" : kind == ArtKind.Logo ? "Logo" : "Wallpaper") + " aplicado. Escolha outro, ou volte.";
    }

    private async void OnGpReset(object sender, RoutedEventArgs e)
    {
        if (_detail is not { } card) return;
        if (!App.Settings.GameOverrides.TryGetValue(card.Key, out var o)) { Say("Este jogo já usa a arte original."); return; }
        var cover = o.CoverPath; var back = o.BackdropPath; var logo = o.LogoPath;
        await EditOverrideAsync(card.Key, x => { x.CoverPath = null; x.BackdropPath = null; x.LogoPath = null; });
        DeleteQuietly(cover); DeleteQuietly(back); DeleteQuietly(logo);
        GpMenuReset.Visibility = Visibility.Collapsed;
        ShowGpMode("hint");
        GpHint.Text = "Capa e wallpaper originais restaurados.";
        GpMenuName.Focus();
    }

    private static void DeleteQuietly(string? path)
    {
        try { if (path is not null && File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Edits the override of one game, saves it and shows the change in the lists and on the open page.</summary>
    private async Task EditOverrideAsync(string key, Action<GameOverride> edit)
    {
        var overrides = App.Settings.GameOverrides;
        if (!overrides.TryGetValue(key, out var o)) overrides[key] = o = new GameOverride();
        edit(o);
        if (o.IsEmpty) overrides.Remove(key);
        App.Store.Save(App.Settings);

        while (_refreshing) await Task.Delay(100);
        await RefreshAsync();
        if (_notInstalled.Any(c => c.Key == key)) { while (_niRefreshing) await Task.Delay(100); await RefreshNotInstalledAsync(); }

        var fresh = _cards.TryGetValue(key, out var a) ? a : _niCards.TryGetValue(key, out var b) ? b : null;
        if (fresh is null) return;
        if (!ReferenceEquals(fresh, _detail))
        {
            if (_detail is not null) _detail.PropertyChanged -= OnDetailCardChanged;
            _detail = fresh;
            fresh.PropertyChanged += OnDetailCardChanged;
        }
        fresh.EnsureWideLoaded();
        fresh.EnsureCoverLoaded();
        DTitle.Text = fresh.Name;
        GpTitle.Text = "Opções · " + fresh.Name;
        DetailBg.Source = fresh.HeroArt ?? DetailBg.Source;
    }

    // ---- Achievements ------------------------------------------------------------------------------------------------

    private static string? AchievementProblemText(string? problem) => problem switch
    {
        "noid" => "Não achei a sua conta da Steam para ler as conquistas.",
        "private" => "Não consegui ler as conquistas. Se o seu perfil da Steam estiver privado, deixe \"Detalhes do jogo\" como Público e tente de novo.",
        "none" => "Este jogo não tem conquistas.",
        "signin" => "Entre na sua conta da Epic em Configurações > Integrações para ver as conquistas.",
        "source" => "Conquistas só estão disponíveis para jogos da Steam, da Epic e emulados (RetroAchievements).",
        "rakey" => "Salve o seu usuário e a chave do RetroAchievements em Configurações > Contas para ver as conquistas dos jogos emulados.",
        "rabadkey" => "O RetroAchievements não aceitou o usuário ou a chave. Confira os dois em Configurações > Contas.",
        "nomatch" => "Este jogo não foi encontrado no RetroAchievements (ou a ROM é de uma versão sem conquistas).",
        "fetch" => "Não consegui carregar as conquistas agora. Tente de novo mais tarde.",
        _ => null,
    };

    private Button BuildAchievementRow(Achievement a, bool showState)
    {
        var icon = new Image { Width = 52, Height = 52, Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Center, Opacity = a.Unlocked || !showState ? 1 : 0.55 };
        if (!string.IsNullOrEmpty(a.IconUrl)) _ = SetThumbAsync(icon, a.IconUrl, 104);

        var text = new StackPanel { Margin = new Thickness(16, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = a.Hidden ? "Conquista oculta" : a.Name, FontSize = 20, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var desc = a.Hidden ? "Continue jogando para descobrir." : a.Description ?? "";
        if (desc.Length > 0)
            text.Children.Add(new TextBlock { Text = desc, FontSize = 15, Foreground = (Brush)FindResource("TextMuted"), TextTrimming = TextTrimming.CharacterEllipsis });

        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        if (showState && a.Unlocked)
            right.Children.Add(new TextBlock { Text = a.UnlockedAt is { } at ? $"Desbloqueada em {at.LocalDateTime:dd/MM/yyyy}" : "Desbloqueada", FontSize = 14, Foreground = (Brush)FindResource("TextMuted"), HorizontalAlignment = HorizontalAlignment.Right });
        if (a.RarityPercent is { } rarity)
            right.Children.Add(new TextBlock { Text = $"{rarity:0.#}% dos jogadores", FontSize = 14, Foreground = (Brush)FindResource("TextMuted"), HorizontalAlignment = HorizontalAlignment.Right });

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(icon);
        Grid.SetColumn(text, 1); grid.Children.Add(text);
        Grid.SetColumn(right, 2); grid.Children.Add(right);
        return new Button { Style = (Style)FindResource("ListRow"), Content = grid };
    }

    // ---- Hide ---------------------------------------------------------------------------------------------------------

    private void OnGpHide(object sender, RoutedEventArgs e)
    {
        if (_detail is not { } card) return;
        if (!_gpHideArmed)
        {
            _gpHideArmed = true;
            GpMenuHideText.Text = "Aperte de novo para ocultar";
            _gpHideTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            _gpHideTimer.Tick -= OnGpHideDisarm;
            _gpHideTimer.Tick += OnGpHideDisarm;
            _gpHideTimer.Start();
            return;
        }

        _gpHideTimer?.Stop();
        _gpHideArmed = false;
        App.Settings.HiddenGames[card.Key] = card.Game.OriginalName ?? card.Game.Name;
        App.Store.Save(App.Settings);
        CloseGameOptions();
        CloseDetails();
        Say($"{card.Name} foi ocultado. Para mostrar de novo: Perfil > Configurações > Interface.");
        _ = RefreshAsync();
    }

    private void OnGpHideDisarm(object? sender, EventArgs e)
    {
        _gpHideTimer?.Stop();
        _gpHideArmed = false;
        GpMenuHideText.Text = "Ocultar jogo";
    }
}
