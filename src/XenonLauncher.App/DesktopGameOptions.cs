using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using XenonLauncher.Core;
using XenonLauncher.Core.Emulation;
using XenonLauncher.Core.Settings;

namespace XenonLauncher.App;

// Desktop mode: the pencil next to the game's buttons. Rename the game and change its cover, logo and wallpaper (SteamGridDB).
// Same overrides as the fullscreen mode: what the user picks is saved apart and the store's own data is never touched.
public partial class DesktopWindow
{
    private readonly Dictionary<string, int?> _gridIds = new();

    private static bool Core_EpicHasArgs(GameCard card) => XenonLauncher.Core.Epic.Legendary.IsDownloaded && XenonLauncher.Core.Epic.Legendary.IsInstalledByLegendary(card.Game.Id);

    private void OnGameOptionsClick(object sender, RoutedEventArgs e)
    {
        if (_selected is not { } card) return;
        var light = DesktopTheme.IsLight();
        var window = new Window
        {
            Title = AppTexts.T("Opções do jogo") + " · " + card.Name, Owner = this, Width = 760, Height = 660, MinWidth = 520, MinHeight = 420,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, FontSize = 14,
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
        };
        DesktopTheme.Apply(window.Resources, light, false);
        window.SetResourceReference(Window.BackgroundProperty, "DBack");
        window.Background = new SolidColorBrush(light ? Color.FromRgb(0xF3, 0xF3, 0xF3) : Color.FromRgb(0x20, 0x20, 0x20));
        window.SetResourceReference(Window.ForegroundProperty, "DText");

        Button Btn(string text, string style = "DOutlineButton")
        {
            var b = new Button { Content = AppTexts.T(text), Style = (Style)FindResource(style), Margin = new Thickness(0, 0, 8, 0), MinWidth = 90 };
            return b;
        }
        TextBlock Soft(string text, double size = 13, Thickness? margin = null)
        {
            var t = new TextBlock { Text = AppTexts.T(text), FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = margin ?? new Thickness(0, 0, 0, 0) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "DTextSoft");
            return t;
        }

        var root = new Grid { Margin = new Thickness(20) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var title = new TextBlock { Text = card.Name, FontSize = 22, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        var head = new StackPanel();
        head.Children.Add(title);
        root.Children.Add(head);

        // Launch options: extra arguments added when the game starts
        head.Children.Add(Soft(card.Game.Source == "Epic" && !Core_EpicHasArgs(card) ? "Opções de inicialização (Epic: só funcionam em jogos instalados pelo Xenon)" : "Opções de inicialização", 13, new Thickness(0, 14, 0, 4)));
        var launchRow = new Grid();
        launchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        launchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var launchBox = new TextBox { Text = App.Settings.LaunchOptions.GetValueOrDefault(card.Key) ?? "", Height = 34, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 0, 8, 0), ToolTip = "-windowed -novid" };
        launchBox.SetResourceReference(TextBox.BackgroundProperty, "DHover");
        launchBox.SetResourceReference(TextBox.ForegroundProperty, "DText");
        launchBox.SetResourceReference(TextBox.BorderBrushProperty, "DStroke");
        launchBox.SetResourceReference(TextBox.CaretBrushProperty, "DText");
        var saveLaunch = Btn("Salvar opções", "DAccentButton");
        saveLaunch.Margin = new Thickness(0);
        saveLaunch.Click += (_, _) =>
        {
            var value = new string(launchBox.Text.Where(c => !char.IsControl(c)).ToArray()).Trim();
            if (value.Length == 0) App.Settings.LaunchOptions.Remove(card.Key); else App.Settings.LaunchOptions[card.Key] = value;
            App.Store.Save(App.Settings);
            saveLaunch.Content = AppTexts.T("Salvo");
        };
        launchBox.TextChanged += (_, _) => saveLaunch.Content = AppTexts.T("Salvar opções");
        Grid.SetColumn(saveLaunch, 1);
        launchRow.Children.Add(launchBox); launchRow.Children.Add(saveLaunch);
        head.Children.Add(launchRow);

        // Emulator of this game (emulated games only)
        if (GameEmulatorChoice.Applies(card.Game))
        {
            var emuRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
            var emuBtn = Btn(AppTexts.T("Emulador") + ": " + AppTexts.T(GameEmulatorChoice.CurrentLabel(card.Game)));
            emuBtn.Margin = new Thickness(0, 0, 10, 0);
            emuBtn.Click += (_, _) =>
            {
                var label = GameEmulatorChoice.Next(card.Game);
                emuBtn.Content = AppTexts.T("Emulador") + ": " + AppTexts.T(label);
                _ = RefreshAsync();
            };
            emuRow.Children.Add(emuBtn);
            emuRow.Children.Add(Soft("Clique para trocar. Automático segue a escolha da plataforma.", 12, new Thickness(0, 7, 0, 0)));
            head.Children.Add(emuRow);
        }

        // Widescreen / 60 FPS of this game (PS2 in PCSX2)
        if (Ps2GameChoice.Info(card.Game) is { Any: true } ps2)
        {
            var ps2Row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
            foreach (var wide in new[] { true, false })
            {
                var isWide = wide;
                var b = Btn(Ps2GameChoice.Label(ps2, isWide));
                b.Margin = new Thickness(0, 0, 10, 0);
                b.Click += (_, _) => { b.Content = Ps2GameChoice.Toggle(ps2, isWide); };
                ps2Row.Children.Add(b);
            }
            ps2Row.Children.Add(Soft("Patches do PCSX2 para este jogo. Valem na próxima vez que ele abrir.", 12, new Thickness(0, 7, 0, 0)));
            head.Children.Add(ps2Row);
        }

        // Other per-game improvements (DuckStation patches, PPSSPP resolution)
        if (card.Game.Source == "Emulator")
            foreach (var tweak in GameTweaks.For(card.Game.Platform, card.Game.RomPath, card.Game.ExecutablePath).Take(8))
            {
                var t = tweak;
                var b = Btn(AppTexts.T(t.Title) + ": " + AppTexts.T(t.Value()));
                b.Margin = new Thickness(0, 14, 0, 0);
                b.HorizontalAlignment = HorizontalAlignment.Left;
                b.Click += (_, _) =>
                {
                    if (!t.Step()) { b.Content = AppTexts.T("Feche o emulador antes de mudar isso."); return; }
                    b.Content = AppTexts.T(t.Title) + ": " + AppTexts.T(t.Value());
                };
                head.Children.Add(b);
            }

        // Name
        var nameRow = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        nameRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        nameRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        nameRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var nameBox = new TextBox { Text = card.Name, Height = 34, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 0, 8, 0) };
        nameBox.SetResourceReference(TextBox.BackgroundProperty, "DHover");
        nameBox.SetResourceReference(TextBox.ForegroundProperty, "DText");
        nameBox.SetResourceReference(TextBox.BorderBrushProperty, "DStroke");
        nameBox.SetResourceReference(TextBox.CaretBrushProperty, "DText");
        var saveName = Btn("Salvar nome", "DAccentButton");
        var resetName = Btn("Nome original");
        resetName.Margin = new Thickness(0);
        Grid.SetColumn(saveName, 1); Grid.SetColumn(resetName, 2);
        nameRow.Children.Add(nameBox); nameRow.Children.Add(saveName); nameRow.Children.Add(resetName);
        Grid.SetRow(nameRow, 1); root.Children.Add(nameRow);

        // Art buttons
        var artRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
        var cover = Btn("Trocar capa"); var logo = Btn("Trocar logo"); var wall = Btn("Trocar wallpaper"); var reset = Btn("Restaurar arte original");
        artRow.Children.Add(cover); artRow.Children.Add(logo); artRow.Children.Add(wall); artRow.Children.Add(reset);
        Grid.SetRow(artRow, 2); root.Children.Add(artRow);

        var status = Soft("Escolha o que mudar. As imagens vêm do SteamGridDB.", 13, new Thickness(0, 12, 0, 8));
        Grid.SetRow(status, 3); root.Children.Add(status);

        var tiles = new WrapPanel();
        var scroll = new ScrollViewer { Content = tiles, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(scroll, 4); root.Children.Add(scroll);

        var close = Btn("Fechar", "DAccentButton");
        close.HorizontalAlignment = HorizontalAlignment.Right; close.Margin = new Thickness(0, 12, 0, 0);
        close.Click += (_, _) => window.Close();
        Grid.SetRow(close, 5); root.Children.Add(close);
        window.Content = root;

        CancellationTokenSource? cts = null;
        void UpdateReset() => reset.IsEnabled = App.Settings.GameOverrides.TryGetValue(card.Key, out var o) && (o.CoverPath is not null || o.BackdropPath is not null || o.LogoPath is not null);
        UpdateReset();
        window.Closed += (_, _) => cts?.Cancel();

        saveName.Click += async (_, _) =>
        {
            var store = card.Game.OriginalName ?? card.Game.Name;
            var name = GameOverrides.NormalizeName(nameBox.Text, store);
            await EditOverrideAsync(card.Key, o => o.Name = name);
            status.Text = AppTexts.T(name is null ? "Nome original restaurado." : "Nome atualizado.");
            title.Text = name ?? store;
        };
        resetName.Click += async (_, _) =>
        {
            await EditOverrideAsync(card.Key, o => o.Name = null);
            nameBox.Text = card.Game.OriginalName ?? card.Game.Name;
            title.Text = nameBox.Text;
            status.Text = AppTexts.T("Nome original restaurado.");
        };
        reset.Click += async (_, _) =>
        {
            if (!App.Settings.GameOverrides.TryGetValue(card.Key, out var o)) return;
            var (c, b, l) = (o.CoverPath, o.BackdropPath, o.LogoPath);
            await EditOverrideAsync(card.Key, x => { x.CoverPath = null; x.BackdropPath = null; x.LogoPath = null; });
            DeleteQuietly(c); DeleteQuietly(b); DeleteQuietly(l);
            tiles.Children.Clear();
            status.Text = AppTexts.T("Capa e wallpaper originais restaurados.");
            UpdateReset();
        };

        async Task Load(ArtKind kind)
        {
            cts?.Cancel();
            var my = cts = new CancellationTokenSource();
            tiles.Children.Clear();
            var what = kind == ArtKind.Cover ? "capas" : kind == ArtKind.Logo ? "logos" : "wallpapers";
            if (App.Settings.SteamGridDbApiKey is not { Length: > 0 } apiKey)
            {
                status.Text = AppTexts.T("Para escolher imagens do SteamGridDB, cadastre a sua chave gratuita em Configurações > Integrações.");
                return;
            }
            status.Text = AppTexts.T("Buscando no SteamGridDB…");
            try
            {
                var (id, images) = await SteamGridDb.FirstWithImagesAsync(LibraryService.Web, apiKey, card.Game, (gameId, token) =>
                    kind == ArtKind.Background ? SteamGridDb.GetWideHeroesAsync(LibraryService.Web, apiKey, gameId, token)
                    : kind == ArtKind.Cover ? SteamGridDb.GetSquareCoversAsync(LibraryService.Web, apiKey, gameId, token)
                    : SteamGridDb.GetImagesAsync(LibraryService.Web, apiKey, gameId, kind, token), my.Token);
                if (my.IsCancellationRequested) return;
                if (id is null) { status.Text = AppTexts.T("Este jogo não foi encontrado no SteamGridDB."); return; }
                status.Text = images.Count == 0 ? AppTexts.T("Nenhuma imagem encontrada no SteamGridDB para este jogo.") : $"{images.Count} {AppTexts.T(what)} · " + AppTexts.T("escolha uma para usar");
                foreach (var art in images.Take(60)) tiles.Children.Add(MakeTile(art, kind, status, UpdateReset, card));
            }
            catch (UnauthorizedAccessException) { status.Text = AppTexts.T("O SteamGridDB recusou a chave. Confira em Configurações > Integrações."); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
            {
                if (!my.IsCancellationRequested) status.Text = AppTexts.T("Não foi possível acessar o SteamGridDB. Verifique a internet.");
            }
        }
        cover.Click += (_, _) => _ = Load(ArtKind.Cover);
        logo.Click += (_, _) => _ = Load(ArtKind.Logo);
        wall.Click += (_, _) => _ = Load(ArtKind.Background);

        window.ShowDialog();
    }

    private Button MakeTile(ArtImage art, ArtKind kind, TextBlock status, Action updateReset, GameCard card)
    {
        var (w, h) = kind == ArtKind.Cover ? (150.0, 150.0) : kind == ArtKind.Logo ? (210.0, 100.0) : (260.0, 86.0);
        var image = new Image { Stretch = kind == ArtKind.Logo ? Stretch.Uniform : Stretch.UniformToFill, Width = w, Height = h };
        var button = new Button { Content = image, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand, ToolTip = art.Width > 0 ? $"{art.Width} × {art.Height}" : null };
        button.SetResourceReference(Button.BackgroundProperty, "DHover");
        button.Click += async (_, _) =>
        {
            status.Text = AppTexts.T("Baixando…");
            var extension = Path.GetExtension(new Uri(art.Url).AbsolutePath);
            if (extension.Length is 0 or > 5) extension = ".png";
            var safe = string.Concat(card.Key.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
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
                status.Text = AppTexts.T("O download falhou. Tente outra imagem.");
                return;
            }
            if (await ImageLoader.LoadAsync(destination, 64) is null)
            {
                DeleteQuietly(destination);
                status.Text = AppTexts.T("Esse formato de imagem não é suportado. Tente outra.");
                return;
            }
            string? old = null;
            if (App.Settings.GameOverrides.TryGetValue(card.Key, out var current)) old = kind == ArtKind.Cover ? current.CoverPath : kind == ArtKind.Logo ? current.LogoPath : current.BackdropPath;
            await EditOverrideAsync(card.Key, o => { if (kind == ArtKind.Cover) o.CoverPath = destination; else if (kind == ArtKind.Logo) o.LogoPath = destination; else o.BackdropPath = destination; });
            DeleteQuietly(old);
            updateReset();
            status.Text = AppTexts.T(kind == ArtKind.Cover ? "Capa aplicada." : kind == ArtKind.Logo ? "Logo aplicado." : "Wallpaper aplicado.") + " " + AppTexts.T("Escolha outro, ou feche.");
        };
        _ = LoadThumbAsync(image, art.ThumbUrl, kind == ArtKind.Cover ? 300 : kind == ArtKind.Logo ? 420 : 520);
        return button;
    }

    private static async Task LoadThumbAsync(Image target, string url, int width)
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

    private static void DeleteQuietly(string? path)
    {
        try { if (path is not null && File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private async Task EditOverrideAsync(string key, Action<GameOverride> edit)
    {
        var overrides = App.Settings.GameOverrides;
        if (!overrides.TryGetValue(key, out var o)) overrides[key] = o = new GameOverride();
        edit(o);
        if (o.IsEmpty) overrides.Remove(key);
        App.Store.Save(App.Settings);
        while (_refreshing) await Task.Delay(100);
        await RefreshAsync();
    }
}
