using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using XenonLauncher.Core;
using XenonLauncher.Core.Epic;
using XenonLauncher.Core.Gog;
using XenonLauncher.Core.Steam;

namespace XenonLauncher.App;

// Downloads: one list for the GOG download the launcher makes itself (pause / resume / cancel) and for the Steam and Epic ones
// (those stores do the download; here they are followed, with a shortcut to pause or cancel in the store's own window).
public partial class MainWindow
{
    private sealed class GogJob
    {
        public required string Name { get; init; }
        public string Phase { get; set; } = "Preparando";
        public long Done { get; set; }
        public long Total { get; set; }
        public bool CanPause { get; set; } = true;
        public GogDownloadControl Control { get; } = new();
        public CancellationTokenSource Cancel { get; } = new();
    }

    private sealed record DlEntry(string Key, string Source, string Name, string State, long Done, long Total, bool Indeterminate)
    {
        public double Fraction => Total > 0 ? Math.Clamp((double)Done / Total, 0, 1) : 0;
    }

    private GogJob? _gogJob;
    private IReadOnlyList<DownloadInfo> _steamDownloads = Array.Empty<DownloadInfo>();
    private readonly DispatcherTimer _dlTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private DateTime _dlUiAt = DateTime.MinValue;
    private string _dlSignature = "";
    private readonly Dictionary<string, (ProgressBar Bar, TextBlock Detail)> _dlRows = new();

    private void StartDownloadWatch()
    {
        _dlTimer.Tick += async (_, _) => { if (IsActive) await PollDownloadsAsync(); };
        _dlTimer.Start();
        _ = PollDownloadsAsync();
    }

    // ---- Current downloads ------------------------------------------------------------------------------------------

    private List<DlEntry> CurrentDownloads()
    {
        var list = new List<DlEntry>();
        if (_gogJob is { } j)
            list.Add(new DlEntry("gog", "GOG", j.Name, j.Control.Paused ? "Pausado" : j.Total == 0 ? j.Phase : "Baixando", j.Done, j.Total, j.Total == 0));
        foreach (var d in _steamDownloads)
            list.Add(new DlEntry("steam:" + d.AppId, "Steam", d.Name,
                d.Status == DownloadStatus.Paused ? "Pausado" : d.Status == DownloadStatus.Waiting ? "Na fila" : d.IsUpdate ? "Atualizando" : "Baixando",
                d.BytesDone, d.BytesTotal, d.BytesTotal == 0));
        foreach (var (id, info) in _epicInstalling)
            list.Add(new DlEntry("epic:" + id, "Epic", info.Name, "Instalando pelo Epic Games Launcher", 0, 0, true));
        return list;
    }

    private readonly HashSet<string> _steamSeen = new();

    /// <summary>Reads the progress Steam writes into its manifests; a download that disappears from there has finished.</summary>
    private async Task PollDownloadsAsync()
    {
        if (_library.SteamPath is { } steam)
        {
            try
            {
                var read = await Task.Run(() => SteamDownloads.Read(steam).ToList());
                var now = read.Select(d => d.AppId).ToHashSet();
                var done = _steamDownloads.Where(d => !now.Contains(d.AppId)).ToList();
                _steamDownloads = read;
                _steamSeen.UnionWith(now);
                foreach (var d in done)
                {
                    _notes.Add(d.IsUpdate ? "Atualização concluída" : "Download concluído", $"{d.Name} terminou de {(d.IsUpdate ? "atualizar" : "baixar")} (Steam).", "");
                    UpdateBell();
                    _ = RefreshAsync();
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        UpdateDownloadsUi();
    }

    private static string Percent(double fraction) => $"{(int)Math.Round(fraction * 100)}%";

    /// <summary>The top-bar button and the profile row follow the list; the panel (when open) is refreshed.</summary>
    private void UpdateDownloadsUi(bool throttle = false)
    {
        if (throttle && (DateTime.UtcNow - _dlUiAt).TotalMilliseconds < 400) return;
        _dlUiAt = DateTime.UtcNow;
        var list = CurrentDownloads();
        DownloadButton.Visibility = list.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var measured = list.Where(d => !d.Indeterminate).ToList();
        DownloadPercent.Text = measured.Count == 1 && list.Count == 1 ? Percent(measured[0].Fraction) : list.Count > 1 ? list.Count.ToString() : "";
        ProfileDownloadsText.Text = list.Count > 0 ? $"Downloads ({list.Count})" : "Downloads";
        if (_panel == "Downloads") RefreshDownloadsPanel(list);
    }

    // ---- Panel ------------------------------------------------------------------------------------------------------

    private void OnDownloadsClick(object sender, RoutedEventArgs e) => TogglePanel("Downloads");

    private void FocusDownloads()
    {
        var first = DlList.Children.OfType<Border>().Select(b => FirstButton(b)).FirstOrDefault(b => b is not null);
        (first ?? (UIElement?)(DownloadButton.Visibility == Visibility.Visible ? DownloadButton : ProfileButton))?.Focus();
    }

    private void RefreshDownloadsPanel(List<DlEntry> list)
    {
        var signature = string.Join("|", list.Select(d => d.Key + ":" + d.State));
        if (signature == _dlSignature && _dlRows.Count == list.Count)
        {
            // Same downloads, same state: only the numbers move (the buttons keep the focus).
            foreach (var d in list)
                if (_dlRows.TryGetValue(d.Key, out var row)) FillRow(row.Bar, row.Detail, d);
            return;
        }

        string? focusTag = (Keyboard.FocusedElement as Button)?.Tag as string;
        _dlSignature = signature;
        _dlRows.Clear();
        DlList.Children.Clear();
        DlEmpty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var d in list) DlList.Children.Add(MakeDownloadCard(d));
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_panel != "Downloads") return;
            var target = focusTag is null ? null : AllButtons(DlList).FirstOrDefault(b => b.Tag as string == focusTag);
            if (target is not null) target.Focus(); else FocusDownloads();
        }), DispatcherPriority.Loaded);
    }

    private static IEnumerable<Button> AllButtons(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Button b) yield return b;
            foreach (var inner in AllButtons(child)) yield return inner;
        }
    }

    private static void FillRow(ProgressBar bar, TextBlock detail, DlEntry d)
    {
        bar.Visibility = d.Indeterminate ? Visibility.Collapsed : Visibility.Visible;
        bar.Value = d.Fraction;
        detail.Text = d.Indeterminate
            ? $"{d.Source}  ·  {d.State}"
            : $"{d.Source}  ·  {d.State}  ·  {FormatBytes(d.Done)} de {FormatBytes(d.Total)}  ·  {Percent(d.Fraction)}";
    }

    private Border MakeDownloadCard(DlEntry d)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = d.Name, FontSize = 26, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var detail = new TextBlock { FontSize = 19, Foreground = (Brush)FindResource("TextSoft"), Margin = new Thickness(0, 4, 0, 10), TextTrimming = TextTrimming.CharacterEllipsis };
        stack.Children.Add(detail);
        var bar = new ProgressBar { Style = (Style)FindResource("SlimBar"), Margin = new Thickness(0, 0, 0, 12) };
        stack.Children.Add(bar);
        FillRow(bar, detail, d);
        _dlRows[d.Key] = (bar, detail);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        Button Make(string text, string tag)
        {
            var b = new Button { Style = (Style)FindResource("ToolButton"), Content = text, Tag = tag, Height = 46, FontSize = 18, Margin = new Thickness(0, 0, 12, 0) };
            b.Click += OnDownloadAction;
            buttons.Children.Add(b);
            return b;
        }

        switch (d.Source)
        {
            case "GOG":
                if (_gogJob is { CanPause: true }) Make(d.State == "Pausado" ? "Retomar" : "Pausar", "gog:pause").IsEnabled = d.Total > 0;
                Make("Cancelar", "gog:cancel");
                break;
            case "Steam":
                Make("Pausar ou cancelar na Steam", d.Key + ":open");
                break;
            case "Epic":
                Make("Pausar ou cancelar na Epic", d.Key + ":open");
                Make("Parar de acompanhar", d.Key + ":forget");
                break;
        }
        stack.Children.Add(buttons);
        return new Border { Background = (Brush)FindResource("Surface"), CornerRadius = new CornerRadius(20), Padding = new Thickness(22, 18, 22, 16), Margin = new Thickness(0, 0, 0, 12), Child = stack };
    }

    private void OnDownloadAction(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        switch (tag.Split(':')[0], tag.Split(':').Last())
        {
            case ("gog", "pause"):
                if (_gogJob is { } pausing) { if (pausing.Control.Paused) pausing.Control.Resume(); else pausing.Control.Pause(); }
                break;
            case ("gog", "cancel"):
                if (_gogJob is { } job) { job.Control.Resume(); job.Cancel.Cancel(); Say($"Cancelando o download de {job.Name}…"); }
                break;
            case ("steam", "open"):
                OpenUrl("steam://open/downloads");
                break;
            case ("epic", "open"):
                try
                {
                    if (EpicProvider.FindLauncherExe() is { } exe)
                        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! })?.Dispose();
                    else Say("Não achei o Epic Games Launcher.");
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { Say("Não consegui abrir o Epic Games Launcher."); }
                break;
            case ("epic", "forget"):
                _epicInstalling.Remove(tag[5..^7]);
                break;
        }
        UpdateDownloadsUi();
    }

    // ---- GOG ---------------------------------------------------------------------------------------------------------

    private static string GogGamesRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Games", "GOG");

    private static string FormatBytes(long bytes) =>
        bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} GB" : bytes >= 1L << 20 ? $"{bytes / (double)(1L << 20):0} MB" : bytes > 0 ? $"{bytes / 1024} KB" : "0 MB";

    /// <summary>
    /// GOG has no install command: the files come straight from GOG's servers, chunk by chunk, into Games\GOG\&lt;game&gt;.
    /// If that does not work for the game, the offline installer is downloaded; as a last resort GOG Galaxy or the store page opens.
    /// </summary>
    private async Task InstallGogGameAsync(GameCard card)
    {
        if (_gogJob is not null) { Say("Já há um download da GOG em andamento. Veja em Downloads."); return; }
        var tokens = await _library.FreshGogTokensAsync();
        if (tokens is null) { OpenGogFallback(card); return; }

        _gogJob = new GogJob { Name = card.Name };
        UpdateDownloadsUi();
        try
        {
            if (await TryInstallGogDirectAsync(card, tokens, _gogJob)) return;
            await InstallGogOfflineAsync(card, tokens, _gogJob);
        }
        catch (GogSignInException ex) { Say(ex.Message); }
        finally
        {
            _gogJob = null;
            UpdateDownloadsUi();
        }
    }

    /// <summary>True when the game was handled (installed or reported to the user); false to try the offline installer.</summary>
    private async Task<bool> TryInstallGogDirectAsync(GameCard card, GogTokens tokens, GogJob job)
    {
        var game = card.Game;
        var lang = CultureInfo.CurrentUICulture.Name;
        var languages = lang.StartsWith("pt", StringComparison.OrdinalIgnoreCase) ? new[] { "pt-BR", "en-US" }
            : lang.StartsWith("es", StringComparison.OrdinalIgnoreCase) ? new[] { "es-ES", "es-MX", "en-US" } : new[] { "en-US" };
        var downloader = new GogDownloader(LibraryService.DownloadHttp);

        GogInstallPlan plan;
        try
        {
            Say($"Preparando a instalação de {card.Name}…");
            plan = await downloader.PlanAsync(tokens, game.Id, languages, job.Cancel.Token);
        }
        catch (OperationCanceledException) { Say($"Download de {card.Name} cancelado."); return true; }
        catch (Exception ex) when (ex is GogUnsupportedException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return false;
        }

        var folder = Path.Combine(GogGamesRoot, plan.InstallDirectory);
        try
        {
            Directory.CreateDirectory(GogGamesRoot);
            var free = new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace;
            if (free < plan.DiskSize + (500L << 20))
            {
                Say($"Pouco espaço em disco para instalar {card.Name} (precisa de {FormatBytes(plan.DiskSize)}).");
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { /* cannot tell: try anyway */ }

        job.Total = plan.DownloadSize;
        _notes.Add("Download iniciado", $"{card.Name} ({FormatBytes(plan.DownloadSize)}) está sendo baixado para Games\\GOG.", "");
        UpdateBell();
        UpdateDownloadsUi();
        Say($"Baixando {card.Name} ({FormatBytes(plan.DownloadSize)}). Acompanhe em Downloads.");
        var progress = new Progress<(long Done, long Total)>(p =>
        {
            job.Done = p.Done;
            if (p.Total > 0) job.Total = p.Total;
            UpdateDownloadsUi(throttle: true);
        });

        try
        {
            await downloader.DownloadAsync(plan, game.Id, folder, () => _library.FreshGogTokensAsync(), progress, job.Control, job.Cancel.Token);
        }
        catch (OperationCanceledException)
        {
            try { Directory.Delete(folder, true); } catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            _notes.Add("Download cancelado", $"O download de {card.Name} foi cancelado.", "");
            UpdateBell();
            Say($"Download de {card.Name} cancelado.");
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            try { Directory.Delete(folder, true); } catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            Say($"Não consegui instalar {card.Name} direto. Tentando o instalador offline.");
            return false;
        }

        var record = GogOwnInstall.FromInfo(folder, game.Id, card.Name, plan.BuildVersion);
        if (record is null)
        {
            Say($"{card.Name} foi baixado, mas não achei o programa do jogo em Games\\GOG.");
            return true;
        }
        App.Settings.GogInstalls.RemoveAll(g => g.Id == game.Id);
        App.Settings.GogInstalls.Add(record);
        LibraryService.SaveSettings();

        // The download is over: it leaves the Downloads list now, and the game page switches to Jogar as soon as the list is read.
        _gogJob = null;
        UpdateDownloadsUi();
        while (_refreshing) await Task.Delay(100);
        await RefreshAsync();
        _notes.Add("Instalação concluída", $"{card.Name} instalado (GOG).", "");
        UpdateBell();
        Say($"{card.Name} instalado. Ele já está na aba GOG.");
        return true;
    }

    /// <summary>Downloads the game's offline installer (the .exe and its .bin parts) and starts it. Can be cancelled, not paused.</summary>
    private async Task InstallGogOfflineAsync(GameCard card, GogTokens tokens, GogJob job)
    {
        try
        {
            var lang = CultureInfo.CurrentUICulture.Name;
            var wanted = lang.StartsWith("pt", StringComparison.OrdinalIgnoreCase) ? new[] { "Portugu", "Brazil" } : Array.Empty<string>();
            var files = await GogInstallers.GetInstallersAsync(LibraryService.Web, tokens, card.Game.Id, wanted, job.Cancel.Token);
            if (files.Count == 0) { OpenGogFallback(card); return; }

            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "GOG", GogInstallers.SafeFileName(card.Name));
            Directory.CreateDirectory(folder);
            job.CanPause = false;
            job.Phase = "Baixando o instalador";
            job.Total = files.Sum(f => f.Size);
            job.Done = 0;
            UpdateDownloadsUi();
            Say($"Baixando o instalador de {card.Name} ({FormatBytes(job.Total)}). Acompanhe em Downloads.");

            string? installer = null;
            foreach (var file in files)
            {
                var path = Path.Combine(folder, GogInstallers.SafeFileName(file.Name));
                if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) installer ??= path;
                if (File.Exists(path) && file.Size > 0 && new FileInfo(path).Length == file.Size) { job.Done += file.Size; continue; }

                tokens = await _library.FreshGogTokensAsync() ?? throw new GogSignInException("A sessão da GOG expirou. Entre de novo em Configurações.");
                var url = await GogInstallers.ResolveAsync(LibraryService.Web, tokens, file.ManualUrl, job.Cancel.Token);
                if (url is null) throw new HttpRequestException("no download address");

                var part = path + ".part";
                using (var response = await LibraryService.DownloadHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, job.Cancel.Token))
                {
                    response.EnsureSuccessStatusCode();
                    await using var source = await response.Content.ReadAsStreamAsync(job.Cancel.Token);
                    await using var target = File.Create(part);
                    var buffer = new byte[256 * 1024];
                    int read;
                    while ((read = await source.ReadAsync(buffer, job.Cancel.Token)) > 0)
                    {
                        await target.WriteAsync(buffer.AsMemory(0, read), job.Cancel.Token);
                        job.Done += read;
                        UpdateDownloadsUi(throttle: true);
                    }
                }
                File.Move(part, path, overwrite: true);
            }

            _notes.Add("Instalador baixado", $"{card.Name}: instalador baixado em Downloads\\GOG.", "");
            UpdateBell();
            Say($"{card.Name} baixado. Abrindo o instalador…");
            if (installer is not null) Process.Start(new ProcessStartInfo(installer) { UseShellExecute = true, WorkingDirectory = folder })?.Dispose();
            else Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
        }
        catch (OperationCanceledException) { Say($"Download de {card.Name} cancelado."); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            Say($"Não consegui baixar o instalador de {card.Name}. Abri a alternativa.");
            OpenGogFallback(card);
        }
    }

    /// <summary>No installer to download: open GOG Galaxy (install from its library) or the game's page in the store.</summary>
    private void OpenGogFallback(GameCard card)
    {
        try
        {
            if (LibraryService.GalaxyExe is { } exe)
            {
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! })?.Dispose();
                Say($"Abri o GOG Galaxy. Procure {card.Name} na sua biblioteca e clique em Instalar.");
                return;
            }
            Process.Start(new ProcessStartInfo(GogAccountClient.StorePageUrl(card.Game.Slug)) { UseShellExecute = true })?.Dispose();
            Say($"Abri a página de {card.Name} na GOG. Instale o GOG Galaxy ou baixe o instalador de lá.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { Say("Não consegui abrir a GOG."); }
    }
}
