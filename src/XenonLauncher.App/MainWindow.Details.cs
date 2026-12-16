using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using XenonLauncher.Core;

namespace XenonLauncher.App;

// Game page: opens with A on a game; Start plays it right away.
public partial class MainWindow
{
    private GameCard? _detail;
    private UIElement? _detailOrigin;
    private int _detailVersion;

    private void UpdatePageEnabled()
    {
        var settings = SettingsPage.Visibility == Visibility.Visible;
        HomePage.IsEnabled = LibraryPage.IsEnabled = StorePage.IsEnabled = FriendsPage.IsEnabled = AchPage.IsEnabled = _panel is null && _detail is null && !settings;
        DetailsPage.IsEnabled = _panel is null && !settings;
        Dock.IsEnabled = _detail is null && _panel is null && !settings;
        SettingsPage.IsEnabled = _panel is null;
    }

    private static GameCard? FocusedCard() => (Keyboard.FocusedElement as FrameworkElement)?.DataContext is GameCard { Game.Source: not "EmulatorFolder" } card ? card : null; // a console folder is not a game

    /// <summary>Start (or P): opens the game that is highlighted without going through its page.</summary>
    private void PlayFocused()
    {
        if (_panel is not null || SettingsPage.Visibility == Visibility.Visible || GameOptions.Visibility == Visibility.Visible) return;
        var card = _detail ?? FocusedCard() ?? (_page == "Home" && Keyboard.FocusedElement == HeroButton ? _hero : null);
        if (card is not null) Play(card);
    }

    private void OpenDetails(GameCard card)
    {
        Sfx.Play("open");
        var version = ++_detailVersion;
        if (_detail is not null) _detail.PropertyChanged -= OnDetailCardChanged;
        _detailOrigin ??= Keyboard.FocusedElement as UIElement;
        _detail = card;
        card.PropertyChanged += OnDetailCardChanged;
        card.EnsureWideLoaded();
        card.EnsureCoverLoaded();

        DTitle.Text = card.Name;
        card.EnsureLogoLoaded();
        UpdateDetailLogo(card);
        DMeta.Text = card.SourceLabel;
        DChip.Text = "✓  " + (card.Game.NotInstalled ? "Você tem este jogo" : "Instalado no seu computador");
        UpdateUninstallButton(card);
        DDesc.Text = "";
        DDesc.Visibility = Visibility.Collapsed;
        DetailBg.Source = card.HeroArt;
        UpdatePlayButton();
        UpdateDetailFav();
        BuildInfo(card, null);
        _ = EnsureAchCountAsync(card);
        BuildGallery(card, null);
        GalleryScroll.ScrollToHorizontalOffset(0);

        ShowHints();
        DetailsPage.Visibility = Visibility.Visible;
        Motion.Pop(DetailsPage);
        UpdatePageEnabled();
        Dispatcher.BeginInvoke(new Action(() => DetailPlay.Focus()), DispatcherPriority.Loaded);
        _ = LoadDetailsAsync(card, version);
    }

    private void CloseDetails(bool restoreFocus = true)
    {
        if (_detail is null) return;
        _detail.PropertyChanged -= OnDetailCardChanged;
        _detail = null;
        _detailVersion++;
        DetailsPage.Visibility = Visibility.Collapsed;
        ShowHints();
        UpdatePageEnabled();
        var origin = _detailOrigin;
        _detailOrigin = null;
        if (restoreFocus)
            Dispatcher.BeginInvoke(new Action(() => { if (origin is { IsVisible: true, IsEnabled: true }) origin.Focus(); else FocusContent(); }), DispatcherPriority.Loaded);
    }

    /// <summary>On the game page the logo replaces the big title too, when the game has one.</summary>
    private void UpdateDetailLogo(GameCard card)
    {
        var logo = card.Logo;
        DLogo.Source = logo;
        DLogo.Visibility = logo is null ? Visibility.Collapsed : Visibility.Visible;
        DTitle.Visibility = logo is null ? Visibility.Visible : Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetName(DLogo, card.Name);
    }

    private void OnDetailCardChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is GameCard c && e.PropertyName == nameof(GameCard.Logo)) UpdateDetailLogo(c);
        if (sender is GameCard a && e.PropertyName == nameof(GameCard.AchCard)) BuildInfo(a, _infoDetails);
        if (sender is GameCard card && !_detailBgChosen && e.PropertyName is nameof(GameCard.Wide) or nameof(GameCard.Cover))
            DetailBg.Source = card.HeroArt;
    }

    private bool _detailBgChosen;

    private async Task LoadDetailsAsync(GameCard card, int version)
    {
        _detailBgChosen = false;
        var details = await _library.DetailsAsync(card.Game);
        if (version != _detailVersion) return;

        var meta = new List<string>();
        if (!string.IsNullOrWhiteSpace(details.Developer)) meta.Add(details.Developer);
        meta.Add(card.SourceLabel);
        if (details.Genres.Count > 0) meta.Add(string.Join(", ", details.Genres.Take(3)));
        DMeta.Text = string.Join("   •   ", meta);
        if (!string.IsNullOrWhiteSpace(details.Description))
        {
            DDesc.Text = details.Description;
            DDesc.Visibility = Visibility.Visible;
        }
        BuildInfo(card, details);

        var media = await _library.MediaAsync(card.Game);
        if (version != _detailVersion || media is null) return;
        if (media.Shots.Count > 0) BuildGallery(card, media.Shots);
        if (media.Trailer is not null)
        {
            if (media.Shots.Count == 0) BuildGallery(card, null);
            GalleryRow.Children.Insert(0, MakeTrailerTile(media.Trailer)); // right before the first screenshot
        }
    }

    // ---- Info card ------------------------------------------------------------------------------------------

    private GameDetails? _infoDetails;

    private void BuildInfo(GameCard card, GameDetails? details)
    {
        _infoDetails = details;
        DInfo.Children.Clear();
        void Line(string label, string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            DInfo.Children.Add(new TextBlock { Text = label, FontSize = 18, Foreground = (Brush)FindResource("TextMuted"), Margin = new Thickness(0, DInfo.Children.Count == 0 ? 0 : 14, 0, 0) });
            DInfo.Children.Add(new TextBlock { Text = value, FontSize = 24, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        }

        Line("Última vez jogado", card.LastPlayedText);
        var minutes = details?.PlaytimeMinutes ?? (App.Settings.PlayRecords.TryGetValue(card.Key, out var rec) ? rec.Minutes : 0);
        if (minutes > 0) Line("Tempo de jogo", minutes < 60 ? $"{minutes} min" : $"{minutes / 60.0:0.#} h");
        if (card.Game.SizeOnDisk > 0) Line("Espaço no disco", Size(card.Game.SizeOnDisk));
        Line("Lançamento", details?.ReleaseDate);
        Line("Conquistas", card.AchCard);
        if (details?.PlayersNow is { } now && now > 0) Line("Jogando agora na Steam", now.ToString("N0", CultureInfo.CurrentCulture));
        Translator.Refresh(DInfo);
    }

    private static string Size(long bytes) => bytes >= 1L << 30
        ? (bytes / (double)(1L << 30)).ToString("0.0", CultureInfo.CurrentCulture) + " GB"
        : (bytes / (double)(1L << 20)).ToString("0", CultureInfo.CurrentCulture) + " MB";

    // ---- Gallery ----------------------------------------------------------------------------------------------

    private void BuildGallery(GameCard card, IReadOnlyList<ArtImage>? shots)
    {
        StopTrailerPreviews();
        GalleryRow.Children.Clear();
        if (shots is { Count: > 0 })
        {
            foreach (var shot in shots.Take(12)) GalleryRow.Children.Add(MakeShot(RemoteImage(shot.ThumbUrl, 640), () => RemoteImage(shot.Url, 1920)));
            return;
        }

        // Offline or no Steam page: the pictures the launcher already has.
        foreach (var path in new[] { card.Game.BackdropPath, card.Game.CoverPath }.Where(p => p is not null && File.Exists(p)).Distinct())
        {
            var image = new Image { Stretch = Stretch.UniformToFill };
            var button = MakeShot(image, null);
            _ = FillLocalAsync(image, path!, button);
            GalleryRow.Children.Add(button);
        }
    }

    private async Task FillLocalAsync(Image target, string path, Button button)
    {
        var source = await ImageLoader.LoadAsync(path, 900);
        target.Source = source;
        button.Click += (_, _) => { if (source is not null) { DetailBg.Source = source; _detailBgChosen = true; } };
    }

    private static ImageSource RemoteImage(string url, int width)
    {
        var bitmap = new BitmapImage();
        bitmap.DownloadFailed += (_, _) => { }; // no connection: the square stays empty
        bitmap.BeginInit();
        bitmap.UriSource = new Uri(url);
        bitmap.DecodePixelWidth = width;
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.EndInit();
        return bitmap;
    }

    private Button MakeShot(object content, Func<ImageSource>? full)
    {
        var image = content as Image ?? new Image { Source = (ImageSource)content, Stretch = Stretch.UniformToFill };
        var button = new Button { Style = (Style)FindResource("ShotTile"), Content = image };
        button.GotKeyboardFocus += (_, _) => KeepInView(button);
        if (full is not null)
            button.Click += (_, _) => { DetailBg.Source = full(); _detailBgChosen = true; };
        return button;
    }

    // ---- Buttons -------------------------------------------------------------------------------------------------

    private void OnDetailPlay(object sender, RoutedEventArgs e)
    {
        if (_detail is null) return;
        if (_runs.TryGetValue(_detail.Key, out var run))
        {
            if (run.Suspended) { _ = ResumeRunAsync(run, toFront: true); return; } // "Continuar"
            if (run.Running) _ = StopGameAsync(run);   // "Parar"
            if (!run.Stopping) _ = ForceStopAsync(run); // "Iniciando…" / "Forçar fechamento": the game did not open
            return;
        }
        Play(_detail);
    }

    private void OnDetailFav(object sender, RoutedEventArgs e) => ToggleFavorite();

    private void UpdateDetailFav() => DetailFavIcon.Filled = _detail?.IsFavorite == true;

    private void OnDetailStore(object sender, RoutedEventArgs e)
    {
        if (_detail is null) return;
        try { Process.Start(new ProcessStartInfo(GameInfo.StoreUrl(_detail.Game)) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            try { Process.Start(new ProcessStartInfo(GameInfo.StoreWebUrl(_detail.Game)) { UseShellExecute = true }); }
            catch (Exception inner) when (inner is System.ComponentModel.Win32Exception or InvalidOperationException) { Say("Não consegui abrir a loja."); }
        }
    }
}
