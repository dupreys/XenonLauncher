using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using XenonLauncher.Core;

namespace XenonLauncher.App;

// Bell (notifications) and profile panels of the top bar.
public partial class MainWindow
{
    private readonly NotificationStore _notes = new();
    private ProfileInfo _profile = ProfileService.ReadLocal();
    private string? _panel;
    private string _noteTab = "Unread";

    private async Task InitPanelsAsync()
    {
        _notes.Load();
        UpdateBell();
        await ShowProfileAsync();
        _profile = await ProfileService.RefreshOnlineAsync(_profile);
        await ShowProfileAsync();
    }

    private async Task ShowProfileAsync()
    {
        AvatarLetter.Text = string.IsNullOrEmpty(_profile.Name) ? "?" : _profile.Name[..1].ToUpperInvariant();
        ProfileLetter.Text = AvatarLetter.Text;
        ProfileName.Text = _profile.Name;
        ProfileSub.Text = _profile.Subtitle;
        if (_profile.AvatarPath is { } path && await ImageLoader.LoadAsync(path, 200) is { } avatar)
        {
            AvatarImage.Source = avatar;
            ProfileAvatar.Source = avatar;
        }
    }

    /// <summary>Writes the news of this refresh into the bell: games that appeared since the last run.</summary>
    private void TrackLibrary()
    {
        var keys = _all.Select(c => c.Key).ToHashSet();
        var known = _notes.LoadKnown();
        if (known is null)
        {
            if (keys.Count > 0) _notes.Add("Biblioteca pronta", keys.Count == 1 ? "1 jogo encontrado neste computador." : $"{keys.Count} jogos encontrados neste computador.", "");
        }
        else
        {
            var fresh = _all.Where(c => !known.Contains(c.Key)).ToList();
            if (fresh.Count > 3) _notes.Add("Novos jogos na biblioteca", $"{fresh.Count} jogos foram adicionados.", "");
            else foreach (var c in fresh) _notes.Add("Novo jogo na biblioteca", $"{c.Name} foi adicionado.", "");
        }
        if (known is null || keys.Any(k => !known.Contains(k)))
        {
            if (known is not null) keys.UnionWith(known); // a game that vanishes for a moment is not "new" when it returns
            _notes.SaveKnown(keys);
        }
        UpdateBell();
        if (_panel == "Notes") BuildNotes();
    }

    private void UpdateBell() => BellDot.Visibility = _notes.Unread > 0 || _library.Art.Active ? Visibility.Visible : Visibility.Collapsed;

    private readonly DispatcherTimer _artTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    /// <summary>The "downloading covers and wallpapers" card at the top of the bell panel.</summary>
    private void RefreshArtCard()
    {
        var art = _library.Art;
        NoteArt.Visibility = art.Active ? Visibility.Visible : Visibility.Collapsed;
        BellDot.Visibility = _notes.Unread > 0 || art.Active ? Visibility.Visible : Visibility.Collapsed;
        if (!art.Active) return;
        NoteArtBar.Value = art.Total == 0 ? 0 : (double)art.Done / art.Total;
        NoteArtText.Text = $"{art.Done} de {art.Total}" + (art.Current is null ? "" : $" · agora: {art.Current}");
        NoteArtStores.Text = art.Breakdown();
    }

    // ---- Open and close ------------------------------------------------------------------------

    private void OnBellClick(object sender, RoutedEventArgs e) => TogglePanel("Notes");

    private void OnProfileClick(object sender, RoutedEventArgs e) => TogglePanel("Power");

    private void OnOverlayDismiss(object sender, MouseButtonEventArgs e) => ClosePanel();

    private void TogglePanel(string name)
    {
        if (_panel == name) { ClosePanel(); return; }
        _panel = name;
        Sfx.Play("open");
        Overlay.Visibility = TopDim.Visibility = Visibility.Visible;
        NotifPanel.Visibility = name == "Notes" ? Visibility.Visible : Visibility.Collapsed;
        PowerPanel.Visibility = name == "Power" ? Visibility.Visible : Visibility.Collapsed;
        DownloadsPanel.Visibility = name == "Downloads" ? Visibility.Visible : Visibility.Collapsed;
        StatsPanel.Visibility = name == "Stats" ? Visibility.Visible : Visibility.Collapsed;
        MediaPanel.Visibility = name == "Media" ? Visibility.Visible : Visibility.Collapsed;
        AudioPanel.Visibility = name == "Audio" ? Visibility.Visible : Visibility.Collapsed;
        NetworkPanel.Visibility = name == "Network" ? Visibility.Visible : Visibility.Collapsed;
        DesktopModeButton.Visibility = Visibility.Visible;
        DesktopModeButton.IsEnabled = ModeSwitch.Available; // in the Xbox mode it stays in place, dimmed and out of reach
        DesktopModeButton.Opacity = ModeSwitch.Available ? 1 : 0.4;
        FrameworkElement opened = name switch { "Notes" => NotifPanel, "Power" => PowerPanel, "Audio" => AudioPanel, "Network" => NetworkPanel, "Stats" => StatsPanel, "Media" => MediaPanel, _ => DownloadsPanel };
        Motion.Enter(opened, 14, 180);   // the dim and the panel fade in together: no black flash first
        Motion.Fade(TopDim, 180);
        Motion.Fade(OverlayDim, 180);
        _powerArmed = null;
        PowerRestartText.Text = "Reiniciar";
        PowerShutdownText.Text = "Desligar";
        UpdatePageEnabled();
        Translator.Refresh(opened);
        if (name == "Notes") BuildNotes();
        else if (name == "Downloads") { _dlSignature = ""; UpdateDownloadsUi(); }
        else if (name == "Stats") BuildStats();
        else if (name == "Media") BuildMedia();
        else if (name == "Power") _ = FillQuickAsync();
        else if (name == "Audio") RefreshAudio();
        else if (name == "Network") _ = RefreshNetworkAsync();
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (name == "Power") PowerFirst.Focus();
            else if (name == "Downloads") FocusDownloads();
            else if (name == "Stats") StatsPanel.Focus();
            else if (name == "Media") { if (_media is not null) _media.FocusFirst(); MediaPanel.Focus(); if (_media is not null) _media.FocusFirst(); }
            else if (name == "Audio") VolumeRow.Focus();
            else if (name == "Network") FocusNetwork();
            else FocusNotes();
        }), DispatcherPriority.Loaded);
    }

    private void ClosePanel(bool restoreFocus = true)
    {
        if (_panel is null) return;
        var was = _panel;
        _panel = null;
        if (was == "Media") DisposeMedia();
        Overlay.Visibility = TopDim.Visibility = Visibility.Collapsed;
        UpdatePageEnabled();
        if (!restoreFocus) return;
        if (was == "Power") { if (_detail is not null) DetailPlay.Focus(); else FocusContent(); }
        else if (was == "Downloads" && DownloadButton.Visibility == Visibility.Visible) DownloadButton.Focus();
        else (was == "Notes" ? (UIElement)BellButton : ProfileButton).Focus();
    }


    private void OnStatsKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Up or Key.Down)) return;
        StatsScroll.ScrollToVerticalOffset(StatsScroll.VerticalOffset + (e.Key == Key.Down ? 160 : -160));
        e.Handled = true;
    }

    // ---- Notifications ------------------------------------------------------------------------------

    private void OnNoteTabClick(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string tab }) { _noteTab = tab; BuildNotes(); }
    }

    private void OnReadAllClick(object sender, RoutedEventArgs e)
    {
        _notes.MarkAllRead();
        UpdateBell();
        BuildNotes();
    }

    private void OnClearNotesClick(object sender, RoutedEventArgs e)
    {
        _notes.Clear();
        UpdateBell();
        BuildNotes();
        FocusNotes();
    }

    private void BuildNotes()
    {
        NoteTabUnread.IsChecked = _noteTab == "Unread";
        NoteTabAll.IsChecked = _noteTab == "All";
        NoteList.Children.Clear();
        var items = _notes.Items.Where(n => _noteTab == "All" || !n.Read).ToList();
        NoteEmpty.Text = _noteTab == "All" ? "Nenhuma notificação por aqui." : "Você não tem notificações novas.";
        NoteEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var note in items) NoteList.Children.Add(MakeNote(note));
    }

    private void FocusNotes()
    {
        if (NoteList.Children.Count > 0 && NoteList.Children[0] is Button first) first.Focus();
        else (_noteTab == "All" ? NoteTabAll : NoteTabUnread).Focus();
    }

    private Button MakeNote(Note note)
    {
        var grid = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        grid.Children.Add(new Ellipse
        {
            Width = 10, Height = 10, Margin = new Thickness(2, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
            Fill = note.Read ? Brushes.Transparent : new SolidColorBrush(Color.FromRgb(0x7F, 0xD0, 0xFF)),
        });

        var icon = new Border
        {
            Width = 64, Height = 64, CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x8E, 0x4E)),
            Child = new TextBlock { Text = note.Glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 28, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        Grid.SetColumn(icon, 1);
        grid.Children.Add(icon);

        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 10, 0) };
        texts.Children.Add(new TextBlock { Text = note.Title, FontSize = 22, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        texts.Children.Add(new TextBlock { Text = note.Text, FontSize = 20, Foreground = (Brush)FindResource("TextSoft"), TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(texts, 2);
        grid.Children.Add(texts);

        var time = new TextBlock { Text = NotificationStore.Ago(note.Time), FontSize = 20, Foreground = (Brush)FindResource("TextSoft"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 4, 0) };
        Grid.SetColumn(time, 3);
        grid.Children.Add(time);

        var button = new Button { Style = (Style)FindResource("GameRow"), Content = grid, Margin = new Thickness(0, 1, 0, 1) };
        button.Click += (_, _) =>
        {
            if (note.Read) return;
            note.Read = true;
            _notes.Save();
            UpdateBell();
            BuildNotes();
            FocusNotes();
        };
        return button;
    }

    // ---- Quick menu (Select): shortcuts to audio, network, downloads, statistics and settings, plus the power options ----

    private async Task FillQuickAsync()
    {
        var volume = SystemAudio.GetVolume();
        QuickAudioText.Text = SystemAudio.IsMuted() ? AppTexts.T("Mudo") : volume is { } v ? $"{(int)Math.Round(v * 100)}%" : "";
        QuickVolumeBar.Value = SystemAudio.IsMuted() ? 0 : (volume ?? 0) * 100;
        QuickNetText.Text = "";
        var status = await Task.Run(SystemNetwork.ReadStatus);
        if (_panel != "Power") return;
        QuickNetText.Text = status.Ssid is not null || status.WiredName is not null ? AppTexts.T("Conectado") : AppTexts.T("Sem conexão");
        QuickNetName.Text = status.Ssid ?? status.WiredName ?? AppTexts.T("Rede");
    }

    // ---- Power menu (Select) ---------------------------------------------------------------------------

    private string? _powerArmed;

    [System.Runtime.InteropServices.DllImport("powrprof.dll", SetLastError = true)]
    private static extern bool SetSuspendState(bool hibernate, bool force, bool disableWakeEvent);

    private void OnPowerAction(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string action }) return;
        if (action is "Restart" or "Shutdown" && _powerArmed != action)
        {
            // Shutting down by accident would lose the player's game: ask once more.
            _powerArmed = action;
            PowerRestartText.Text = action == "Restart" ? "Aperte de novo" : "Reiniciar";
            PowerShutdownText.Text = action == "Shutdown" ? "Aperte de novo" : "Desligar";
            return;
        }
        ClosePanel(false);
        if (action is "Audio" or "Network" or "Downloads" or "Stats" or "Media") { TogglePanel(action); return; }
        if (action == "Settings") { OpenSettings(); return; }
        if (action == "Refresh") { _ = RefreshAsync(); Say("Atualizando a biblioteca…"); FocusContent(); return; }
        try
        {
            switch (action)
            {
                case "Sleep": _ = SleepPcAsync(); break;
                case "Restart": Process.Start(new ProcessStartInfo("shutdown", "/r /t 0") { CreateNoWindow = true, UseShellExecute = false }); break;
                case "Shutdown": Process.Start(new ProcessStartInfo("shutdown", "/s /t 0") { CreateNoWindow = true, UseShellExecute = false }); break;
                case "Desktop": ModeSwitch.To("Desktop", this); break;
                case "Exit": Application.Current.Shutdown(); break;
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Say("Não consegui executar essa ação.");
        }
    }
}
