using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using XenonLauncher.Core;
using XenonLauncher.Core.Epic;
using XenonLauncher.Core.Gog;
using XenonLauncher.Core.Steam;

namespace XenonLauncher.App;

/// <summary>What a window gives the download center: where messages go, how to reload the library and which window owns dialogs.</summary>
internal interface IDownloadHost
{
    LibraryService Library { get; }
    Window? DialogOwner { get; }
    bool HostActive { get; }
    void Say(string text);
    void Notify(string title, string text);
    Task RefreshLibraryAsync();
}

/// <param name="Kind">"epic", "gog" or "steam": what the buttons act on.</param>
internal sealed record DownloadEntry(string Key, string Kind, string Source, string Name, string State, long Done, long Total, bool Indeterminate,
                                   double Speed = 0, double EtaSeconds = 0, bool CanPause = false, bool Paused = false, bool IsUpdate = false, int QueueIndex = -1, int QueueCount = 0)
{
    public double Fraction => Total > 0 ? Math.Clamp((double)Done / Total, 0, 1) : 0;
}

/// <summary>
/// Every download the launcher runs or follows (Epic with Legendary, GOG straight from GOG, Steam read from its manifests), in one place used
/// by both the full-screen and the desktop mode. It lives for the whole run, so a download goes on when the mode is switched.
/// </summary>
internal sealed class DownloadCenter
{
    private sealed class EpicJob
    {
        public required string Name { get; init; }
        public required bool IsUpdate { get; init; }
        public string Phase { get; set; } = "Preparando";
        public long Done { get; set; }
        public long Total { get; set; }
        public double Speed { get; set; }
        public double EtaSeconds { get; set; }
        public bool Installing { get; set; }
        public bool Paused { get; set; }
        public CancellationTokenSource All { get; } = new();
        public CancellationTokenSource? Run { get; set; }
        public void TogglePause() { Paused = !Paused; if (Paused) Run?.Cancel(); }
        public void CancelAll() { Paused = false; All.Cancel(); Run?.Cancel(); }
    }

    private sealed class GogJob
    {
        public required string Name { get; init; }
        public required bool IsUpdate { get; init; }
        public string Phase { get; set; } = "Preparando";
        public long Done { get; set; }
        public long Total { get; set; }
        public bool CanPause { get; set; } = true;
        public GogDownloadControl Control { get; } = new();
        public CancellationTokenSource Cancel { get; } = new();
    }

    private sealed record QueueItem(int Id, GameCard Card, bool Update);

    // Epic and GOG downloads run one at a time: whatever is asked meanwhile waits here, in order (the user can move or remove them).
    private readonly List<QueueItem> _queue = new();
    private int _queueId;
    private bool _running;

    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private IDownloadHost? _host;
    private EpicJob? _epic;
    private GogJob? _gog;
    private IReadOnlyList<DownloadInfo> _steam = Array.Empty<DownloadInfo>();
    private bool _polling;
    private int _ticks;
    private int _updateTicks;
    private DateTime _changedAt = DateTime.MinValue;

    /// <summary>Raised on the interface thread when the list or a number changed.</summary>
    public event Action? Changed;

    public DownloadCenter() => _timer.Tick += async (_, _) =>
    {
        // Steam's manifests are read every second while something runs or the window is in front, and now and then otherwise.
        if (_epic is not null || _gog is not null || _steam.Count > 0 || (_host?.HostActive ?? false) || ++_ticks % 8 == 0) await PollSteamAsync();
        // Steam games with an update waiting are looked for again every half minute (it only reads the manifests).
        if (++_updateTicks % 30 == 0 && _host is { } host)
            _ = GameUpdates.CheckSteamAsync(host.Library.SteamPath, null, names =>
                host.Notify("Atualização disponível", names.Count == 1 ? $"{names[0]} tem uma atualização." : $"{names.Count} jogos têm atualização: {string.Join(", ", names.Take(3))}."));
    };

    public void Attach(IDownloadHost host)
    {
        _host = host;
        _timer.Start();
        _ = PollSteamAsync();
    }

    public void Detach(IDownloadHost host)
    {
        if (ReferenceEquals(_host, host)) _host = null;
    }

    private void Say(string text) => _host?.Say(text);
    private void Notify(string title, string text) => _host?.Notify(title, text);
    private void Raise(bool throttle = false)
    {
        if (throttle && (DateTime.UtcNow - _changedAt).TotalMilliseconds < 400) return;
        _changedAt = DateTime.UtcNow;
        Changed?.Invoke();
    }

    public bool Busy => _running || _epic is not null || _gog is not null || _queue.Count > 0;

    // ---- The list --------------------------------------------------------------------------------------------------

    public List<DownloadEntry> Current()
    {
        var list = new List<DownloadEntry>();
        if (_epic is { } ej)
            list.Add(new DownloadEntry("epic", "epic", "Epic", ej.Name,
                ej.Paused ? "Pausado" : ej.Installing ? "Instalando" : ej.Total == 0 ? ej.Phase : ej.IsUpdate ? "Atualizando" : "Baixando",
                ej.Done, ej.Total, ej.Total == 0, ej.Paused || ej.Installing ? 0 : ej.Speed, ej.Paused || ej.Installing ? 0 : ej.EtaSeconds,
                CanPause: !ej.Installing && ej.Total > 0, Paused: ej.Paused, IsUpdate: ej.IsUpdate));
        if (_gog is { } gj)
            list.Add(new DownloadEntry("gog", "gog", "GOG", gj.Name,
                gj.Control.Paused ? "Pausado" : gj.Total == 0 ? gj.Phase : gj.IsUpdate ? "Atualizando" : "Baixando",
                gj.Done, gj.Total, gj.Total == 0, CanPause: gj.CanPause && gj.Total > 0, Paused: gj.Control.Paused, IsUpdate: gj.IsUpdate));
        for (var i = 0; i < _queue.Count; i++)
        {
            var q = _queue[i];
            list.Add(new DownloadEntry("queue:" + q.Id, "queue", q.Card.Game.Source, q.Card.Name, "Na fila", 0, 0, true, IsUpdate: q.Update, QueueIndex: i, QueueCount: _queue.Count));
        }
        foreach (var d in _steam)
            list.Add(new DownloadEntry("steam:" + d.AppId, "steam", "Steam", d.Name,
                d.Status == DownloadStatus.Paused ? "Pausado" : d.Status == DownloadStatus.Waiting ? "Na fila" : d.IsUpdate ? "Atualizando" : "Baixando",
                d.BytesDone, d.BytesTotal, d.BytesTotal == 0, d.Status == DownloadStatus.Downloading ? _steamSpeed : 0, IsUpdate: d.IsUpdate));
        return list;
    }

    // ---- Buttons -----------------------------------------------------------------------------------------------------

    public void TogglePause(string kind)
    {
        if (kind == "epic" && _epic is { Installing: false } ep) ep.TogglePause();
        else if (kind == "gog" && _gog is { } gp) { if (gp.Control.Paused) gp.Control.Resume(); else gp.Control.Pause(); }
        Raise();
    }

    public void Cancel(string kind)
    {
        if (kind == "epic" && _epic is { } ec) { ec.CancelAll(); Say($"Cancelando o download de {ec.Name}…"); }
        else if (kind == "gog" && _gog is { } gc) { gc.Control.Resume(); gc.Cancel.Cancel(); Say($"Cancelando o download de {gc.Name}…"); }
        Raise();
    }

    /// <summary>Moves a waiting download up (-1) or down (+1) in the queue.</summary>
    public void MoveQueued(int id, int delta)
    {
        var i = _queue.FindIndex(q => q.Id == id);
        var j = i + delta;
        if (i < 0 || j < 0 || j >= _queue.Count) return;
        (_queue[i], _queue[j]) = (_queue[j], _queue[i]);
        Raise();
    }

    public void RemoveQueued(int id)
    {
        var i = _queue.FindIndex(q => q.Id == id);
        if (i < 0) return;
        Say($"{_queue[i].Card.Name} saiu da fila.");
        _queue.RemoveAt(i);
        Raise();
    }

    private void Enqueue(GameCard card, bool update)
    {
        if (_queue.Any(q => q.Card.Key == card.Key) || _epic?.Name == card.Name || _gog?.Name == card.Name)
        {
            Say($"{card.Name} já está na fila ou baixando. Veja em Downloads.");
            return;
        }
        _queue.Add(new QueueItem(++_queueId, card, update));
        if (_running) Say($"{card.Name} entrou na fila de downloads.");
        Raise();
        if (!_running) StartNext();
    }

    private void StartNext()
    {
        if (_running || _queue.Count == 0) return;
        var next = _queue[0];
        _queue.RemoveAt(0);
        _running = true;
        _ = RunQueuedAsync(next);
    }

    private async Task RunQueuedAsync(QueueItem item)
    {
        try
        {
            if (item.Card.Game.Source == "Epic") await RunEpicAsync(item.Card, item.Update);
            else await RunGogAsync(item.Card, item.Update);
        }
        finally
        {
            _running = false;
            Raise();
            StartNext();
        }
    }

    public void OpenSteamDownloads() => OpenShell("steam://open/downloads");

    private static void OpenShell(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException) { }
    }

    // ---- Steam ------------------------------------------------------------------------------------------------------

    private readonly Dictionary<string, long> _steamEstimate = new();
    private long _netLast;
    private DateTime _netAt = DateTime.MinValue;
    private double _steamSpeed;
    private readonly Dictionary<string, long> _manifestSeen = new();
    private DateTime _quietSince = DateTime.MaxValue;

    /// <summary>Steam's own number lives in its memory and the manifest lags: what arrived on the network since fills the gap (never above 99%).</summary>
    private IReadOnlyList<DownloadInfo> WithLiveProgress(IReadOnlyList<DownloadInfo> read)
    {
        var now = DateTime.UtcNow;
        var received = NetMeter.TotalReceived();
        var delta = _netLast > 0 && received >= _netLast ? received - _netLast : 0;
        var seconds = _netAt == DateTime.MinValue ? 0 : (now - _netAt).TotalSeconds;
        _netLast = received;
        _netAt = now;

        var running = read.Where(d => d.Status == DownloadStatus.Downloading && d.BytesTotal > 0).ToList();
        foreach (var id in _steamEstimate.Keys.Where(k => read.All(d => d.AppId != k)).ToList()) _steamEstimate.Remove(id);
        var rawSpeed = seconds > 0 && running.Count > 0 ? delta / seconds / running.Count : 0;
        _steamSpeed = rawSpeed < 50 * 1024 || _steamSpeed <= 0 ? rawSpeed : _steamSpeed * 0.7 + rawSpeed * 0.3;
        foreach (var id in _manifestSeen.Keys.Where(k => read.All(d => d.AppId != k)).ToList()) _manifestSeen.Remove(id);

        if (running.Count > 0 && rawSpeed < 50 * 1024) { if (_quietSince == DateTime.MaxValue) _quietSince = now; }
        else _quietSince = DateTime.MaxValue;
        var quiet = running.Count > 0 && now - _quietSince > TimeSpan.FromSeconds(5);

        var result = new List<DownloadInfo>(read.Count);
        foreach (var d in read)
        {
            var estimate = _steamEstimate.GetValueOrDefault(d.AppId, d.BytesDone);
            if (!_manifestSeen.TryGetValue(d.AppId, out var seen) || seen != d.BytesDone) { estimate = d.BytesDone; _manifestSeen[d.AppId] = d.BytesDone; }
            else if (d.Status == DownloadStatus.Downloading && d.BytesTotal > 0 && running.Count > 0) estimate += delta / running.Count;
            if (d.BytesTotal > 0) estimate = Math.Min(estimate, (long)(d.BytesTotal * 0.99));
            _steamEstimate[d.AppId] = estimate;
            var shown = estimate > d.BytesDone ? d with { BytesDone = estimate } : d;
            result.Add(quiet && shown.Status == DownloadStatus.Downloading && shown.BytesDone > 0 ? shown with { Status = DownloadStatus.Paused } : shown);
        }
        return result;
    }

    public async Task PollSteamAsync()
    {
        if (_polling) return;
        _polling = true;
        try
        {
            if (_host?.Library.SteamPath is { } steam)
            {
                var read = await Task.Run(() => WithLiveProgress(SteamDownloads.Read(steam)).ToList());
                var now = read.Select(d => d.AppId).ToHashSet();
                var done = _steam.Where(d => !now.Contains(d.AppId)).ToList();
                _steam = read;
                foreach (var d in done)
                {
                    Notify(d.IsUpdate ? "Atualização concluída" : "Download concluído", $"{d.Name} terminou de {(d.IsUpdate ? "atualizar" : "baixar")} (Steam).");
                    _ = _host?.RefreshLibraryAsync();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        finally { _polling = false; }
        Raise();
    }

    // ---- Install / update ------------------------------------------------------------------------------------------

    /// <summary>Epic and GOG download inside the launcher; Steam installs from its own client.</summary>
    public void Install(GameCard card)
    {
        switch (card.Game.Source)
        {
            case "Epic": case "GOG": Enqueue(card, update: false); break;
            default:
                try { Process.Start(new ProcessStartInfo(SteamDownloads.InstallUri(card.Game.Id)) { UseShellExecute = true })?.Dispose(); }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException) { Say("Não consegui abrir a Steam. Ela está instalada?"); return; }
                Notify("Instalação pedida", $"Pedi à Steam para instalar {card.Name}.");
                Say($"Pedi à Steam para instalar {card.Name}. Escolha o disco na janela dela.");
                _ = PollSteamAsync();
                break;
        }
    }

    /// <summary>Updates an installed game: Epic (Legendary), GOG games the launcher installed itself, and Steam (which is asked to start the update it has waiting).</summary>
    public void Update(GameCard card)
    {
        switch (card.Game.Source)
        {
            case "Epic": case "GOG": Enqueue(card, update: true); break;
            case "Steam":
                // Steam opens (or comes to the front) already on the game's page, where its Update button is.
                try { Process.Start(new ProcessStartInfo(SteamDownloads.PageUri(card.Game.Id)) { UseShellExecute = true })?.Dispose(); }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException) { Say("Não consegui abrir a Steam. Ela está instalada?"); return; }
                Notify("Steam", $"Abri a página de {card.Name} na Steam. Clique em Atualizar por lá.");
                Say($"Abri a página de {card.Name} na Steam. Clique em Atualizar por lá.");
                _ = PollSteamAsync();
                _ = GameUpdates.CheckSteamAsync(_host?.Library.SteamPath, null, null);
                break;
        }
    }

    // ---- Epic -------------------------------------------------------------------------------------------------------

    private async Task RunEpicAsync(GameCard card, bool update)
    {
        var game = card.Game;
        var job = _epic = new EpicJob { Name = card.Name, IsUpdate = update };
        Raise();
        var before = !update && Directory.Exists(Legendary.InstallBase) ? Directory.GetDirectories(Legendary.InstallBase) : Array.Empty<string>();
        try
        {
            Say("Preparando o downloader da Epic…");
            if (!await EnsureEpicSignInAsync(job.All.Token)) { if (!update) OpenEpicInstallFallback(card); return; }

            Notify(update ? "Atualização iniciada" : "Download iniciado", $"{card.Name} está sendo {(update ? "atualizado" : "baixado para Games\\Epic")}.");
            Say($"{(update ? "Atualizando" : "Baixando")} {card.Name}. Acompanhe em Downloads.");
            job.Phase = update ? "Atualizando" : "Baixando";
            while (true)
            {
                job.Run = CancellationTokenSource.CreateLinkedTokenSource(job.All.Token);
                void Report(Legendary.InstallProgress p) => _ui.BeginInvoke(new Action(() =>
                {
                    if (p.TotalBytes > 0) job.Total = p.TotalBytes;
                    if (p.DoneBytes > 0) job.Done = p.DoneBytes;
                    job.Speed = p.BytesPerSecond;
                    job.EtaSeconds = p.EtaSeconds;
                    if (p.Installing) job.Installing = true;
                    Raise(throttle: true);
                }));
                try
                {
                    if (update) await Legendary.UpdateAsync(game.Id, Report, job.Run.Token);
                    else await Legendary.InstallAsync(game.Id, Legendary.InstallBase, Report, job.Run.Token);
                    break;
                }
                catch (OperationCanceledException) when (!job.All.IsCancellationRequested)
                {
                    // Paused: wait here; running Legendary again resumes the download.
                    Raise();
                    while (job.Paused && !job.All.IsCancellationRequested) await Task.Delay(400);
                    job.All.Token.ThrowIfCancellationRequested();
                }
            }

            job.Installing = false;
            _epic = null;
            GameUpdates.Clear(game);
            Raise();
            if (_host is { } host) await host.RefreshLibraryAsync();
            Notify(update ? "Atualização concluída" : "Instalação concluída", $"{card.Name} {(update ? "atualizado" : "instalado")} (Epic).");
            Say(update ? $"{card.Name} atualizado." : $"{card.Name} instalado. Ele já está na aba Epic.");
        }
        catch (OperationCanceledException)
        {
            if (!update) DiscardEpicPartial(game.Id, before);
            Notify("Download cancelado", $"O download de {card.Name} foi cancelado.");
            Say($"Download de {card.Name} cancelado.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or Win32Exception)
        {
            Say($"Não consegui {(update ? "atualizar" : "instalar")} {card.Name} pela Epic: {ex.Message}");
        }
        finally
        {
            _epic = null;
            Raise();
        }
    }

    private async Task<bool> EnsureEpicSignInAsync(CancellationToken ct)
    {
        try { await Legendary.EnsureInstalledAsync(ct); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or InvalidDataException) { Say("Não consegui baixar o componente de download da Epic. Confira a internet."); return false; }
        if (await Legendary.IsSignedInAsync(ct)) return true;
        if (Legendary.LauncherSignInFound)
        {
            Say("Entrando com a conta do Epic Games Launcher…");
            if (await Legendary.TryImportLauncherLoginAsync(ct)) return true;
        }
        Say("Entre na Epic uma vez para o launcher poder baixar os jogos.");
        var window = new EpicLoginWindow { Owner = _host?.DialogOwner };
        window.ShowDialog();
        return window.Code is { } code && await Legendary.SignInWithCodeAsync(code, ct);
    }

    /// <summary>Cancelled install: what Legendary had written (the new folder under Games\Epic and its resume data) is removed.</summary>
    private static void DiscardEpicPartial(string appName, string[] before)
    {
        try
        {
            if (Directory.Exists(Legendary.InstallBase))
                foreach (var dir in Directory.GetDirectories(Legendary.InstallBase).Except(before, StringComparer.OrdinalIgnoreCase))
                    Directory.Delete(dir, true);
            var tmp = System.IO.Path.Combine(Legendary.ConfigDir, "tmp");
            if (Directory.Exists(tmp))
                foreach (var file in Directory.GetFiles(tmp, appName + ".*")) File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void OpenEpicInstallFallback(GameCard card)
    {
        var game = card.Game;
        var uri = !string.IsNullOrEmpty(game.CatalogNamespace) && !string.IsNullOrEmpty(game.CatalogItemId)
            ? EpicAccountClient.InstallUri(game.CatalogNamespace, game.CatalogItemId, game.Id)
            : EpicAccountClient.LibraryPageUri;
        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();
            Say($"Não deu para baixar direto. Abri o Epic Games Launcher para instalar {card.Name} lá.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { Say("Não consegui abrir o Epic Games Launcher. Ele está instalado?"); }
    }

    // ---- GOG --------------------------------------------------------------------------------------------------------

    public static string GogGamesRoot => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Games", "GOG");

    private async Task RunGogAsync(GameCard card, bool update)
    {
        if (_host is not { } host) return;
        var tokens = await host.Library.FreshGogTokensAsync();
        if (tokens is null) { if (!update) OpenGogFallback(card); else Say("Entre na sua conta da GOG em Configurações para atualizar."); return; }

        var job = _gog = new GogJob { Name = card.Name, IsUpdate = update };
        Raise();
        try
        {
            if (await TryGogDirectAsync(card, tokens, job, update)) return;
            if (update) { Say($"Não consegui atualizar {card.Name} direto."); return; }
            await GogOfflineAsync(card, tokens, job);
        }
        catch (GogSignInException ex) { Say(ex.Message); }
        finally
        {
            _gog = null;
            Raise();
        }
    }

    private static string[] GogLanguages()
    {
        var lang = CultureInfo.CurrentUICulture.Name;
        return lang.StartsWith("pt", StringComparison.OrdinalIgnoreCase) ? new[] { "pt-BR", "en-US" }
            : lang.StartsWith("es", StringComparison.OrdinalIgnoreCase) ? new[] { "es-ES", "es-MX", "en-US" } : new[] { "en-US" };
    }

    /// <summary>The newest GOG build of a game the launcher installed (for the update check); null when it cannot tell.</summary>
    public static async Task<string?> GogLatestVersionAsync(LibraryService library, string gameId, CancellationToken ct = default)
    {
        try
        {
            var tokens = await library.FreshGogTokensAsync();
            if (tokens is null) return null;
            var plan = await new GogDownloader(LibraryService.DownloadHttp).PlanAsync(tokens, gameId, GogLanguages(), ct);
            return string.IsNullOrEmpty(plan.BuildVersion) ? null : plan.BuildVersion;
        }
        catch (Exception ex) when (ex is GogUnsupportedException or GogSignInException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or OperationCanceledException) { return null; }
    }

    /// <summary>True when the game was handled (installed or reported to the user); false to try the offline installer.</summary>
    private async Task<bool> TryGogDirectAsync(GameCard card, GogTokens tokens, GogJob job, bool update)
    {
        var game = card.Game;
        var host = _host!;
        var downloader = new GogDownloader(LibraryService.DownloadHttp);

        GogInstallPlan plan;
        try
        {
            Say($"Preparando {(update ? "a atualização" : "a instalação")} de {card.Name}…");
            plan = await downloader.PlanAsync(tokens, game.Id, GogLanguages(), job.Cancel.Token);
        }
        catch (OperationCanceledException) { Say($"Download de {card.Name} cancelado."); return true; }
        catch (Exception ex) when (ex is GogUnsupportedException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return false;
        }

        // An update goes into the folder the game already has; a new install into Games\GOG\<game>.
        var own = update ? App.Settings.GogInstalls.FirstOrDefault(g => g.Id == game.Id) : null;
        if (update && own is null) { Say($"{card.Name} não foi instalado pelo launcher: atualize pelo GOG Galaxy."); return true; }
        var folder = own?.Folder ?? System.IO.Path.Combine(GogGamesRoot, plan.InstallDirectory);
        try
        {
            Directory.CreateDirectory(GogGamesRoot);
            var free = new DriveInfo(System.IO.Path.GetPathRoot(folder)!).AvailableFreeSpace;
            if (free < plan.DiskSize + (500L << 20))
            {
                Say($"Pouco espaço em disco para {(update ? "atualizar" : "instalar")} {card.Name} (precisa de {FormatBytes(plan.DiskSize)}).");
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { /* cannot tell: try anyway */ }

        job.Total = plan.DownloadSize;
        Notify(update ? "Atualização iniciada" : "Download iniciado", $"{card.Name} ({FormatBytes(plan.DownloadSize)}) está sendo {(update ? "atualizado" : "baixado para Games\\GOG")}.");
        Raise();
        Say($"{(update ? "Atualizando" : "Baixando")} {card.Name} ({FormatBytes(plan.DownloadSize)}). Acompanhe em Downloads.");
        var progress = new Progress<(long Done, long Total)>(p =>
        {
            job.Done = p.Done;
            if (p.Total > 0) job.Total = p.Total;
            Raise(throttle: true);
        });

        try
        {
            await downloader.DownloadAsync(plan, game.Id, folder, () => host.Library.FreshGogTokensAsync(), progress, job.Control, job.Cancel.Token);
        }
        catch (OperationCanceledException)
        {
            // Cancelling a new install removes it; cancelling an update leaves the game as it was (some files may be half written: update again).
            if (!update) { try { Directory.Delete(folder, true); } catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { } }
            Notify("Download cancelado", $"O download de {card.Name} foi cancelado.");
            Say($"Download de {card.Name} cancelado." + (update ? " Atualize de novo para terminar." : ""));
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            if (!update) { try { Directory.Delete(folder, true); } catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { } }
            Say(update ? $"A atualização de {card.Name} falhou. Tente de novo." : $"Não consegui instalar {card.Name} direto. Tentando o instalador offline.");
            return update;
        }

        var record = GogOwnInstall.FromInfo(folder, game.Id, card.Name, plan.BuildVersion);
        if (record is null)
        {
            Say($"{card.Name} foi baixado, mas não achei o programa do jogo.");
            return true;
        }
        App.Settings.GogInstalls.RemoveAll(g => g.Id == game.Id);
        App.Settings.GogInstalls.Add(record);
        LibraryService.SaveSettings();

        _gog = null;
        GameUpdates.Clear(game);
        Raise();
        await host.RefreshLibraryAsync();
        Notify(update ? "Atualização concluída" : "Instalação concluída", $"{card.Name} {(update ? "atualizado" : "instalado")} (GOG).");
        Say(update ? $"{card.Name} atualizado." : $"{card.Name} instalado. Ele já está na aba GOG.");
        return true;
    }

    /// <summary>Downloads the game's offline installer (the .exe and its .bin parts) and starts it. Can be cancelled, not paused.</summary>
    private async Task GogOfflineAsync(GameCard card, GogTokens tokens, GogJob job)
    {
        var host = _host!;
        try
        {
            var lang = CultureInfo.CurrentUICulture.Name;
            var wanted = lang.StartsWith("pt", StringComparison.OrdinalIgnoreCase) ? new[] { "Portugu", "Brazil" } : Array.Empty<string>();
            var files = await GogInstallers.GetInstallersAsync(LibraryService.Web, tokens, card.Game.Id, wanted, job.Cancel.Token);
            if (files.Count == 0) { OpenGogFallback(card); return; }

            var folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "GOG", GogInstallers.SafeFileName(card.Name));
            Directory.CreateDirectory(folder);
            job.CanPause = false;
            job.Phase = "Baixando o instalador";
            job.Total = files.Sum(f => f.Size);
            job.Done = 0;
            Raise();
            Say($"Baixando o instalador de {card.Name} ({FormatBytes(job.Total)}). Acompanhe em Downloads.");

            string? installer = null;
            foreach (var file in files)
            {
                var path = System.IO.Path.Combine(folder, GogInstallers.SafeFileName(file.Name));
                if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) installer ??= path;
                if (File.Exists(path) && file.Size > 0 && new FileInfo(path).Length == file.Size) { job.Done += file.Size; continue; }

                tokens = await host.Library.FreshGogTokensAsync() ?? throw new GogSignInException("A sessão da GOG expirou. Entre de novo em Configurações.");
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
                        Raise(throttle: true);
                    }
                }
                File.Move(part, path, overwrite: true);
            }

            Notify("Instalador baixado", $"{card.Name}: instalador baixado em Downloads\\GOG.");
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

    private void OpenGogFallback(GameCard card)
    {
        try
        {
            if (LibraryService.GalaxyExe is { } exe)
            {
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = System.IO.Path.GetDirectoryName(exe)! })?.Dispose();
                Say($"Abri o GOG Galaxy. Procure {card.Name} na sua biblioteca e clique em Instalar.");
                return;
            }
            Process.Start(new ProcessStartInfo(GogAccountClient.StorePageUrl(card.Game.Slug)) { UseShellExecute = true })?.Dispose();
            Say($"Abri a página de {card.Name} na GOG. Instale o GOG Galaxy ou baixe o instalador de lá.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { Say("Não consegui abrir a GOG."); }
    }

    // ---- Text helpers shared by the two windows ----------------------------------------------------------------------

    public static string FormatBytes(long bytes) =>
        bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} GB" : bytes >= 1L << 20 ? $"{bytes / (double)(1L << 20):0} MB" : bytes > 0 ? $"{bytes / 1024} KB" : "0 MB";

    /// <summary>"28 min restantes", like the stores show it.</summary>
    public static string TimeLeft(double seconds)
    {
        var span = TimeSpan.FromSeconds(Math.Max(0, seconds));
        var text = span.TotalHours >= 1 ? $"{(int)span.TotalHours} h {span.Minutes:00} min" : span.TotalMinutes >= 1 ? $"{(int)Math.Ceiling(span.TotalMinutes)} min" : "< 1 min";
        return $"{text} {AppTexts.T("restantes")}";
    }

    /// <summary>The line under a download's name: store, state, sizes, percent, speed and time left (translated).</summary>
    public static string Describe(DownloadEntry d)
    {
        var state = AppTexts.T(d.State);
        if (d.Indeterminate)
            return $"{d.Source}  ·  {state}" + (d.Done > 0 ? $"  ·  {FormatBytes(d.Done)} {AppTexts.T("baixados")}" : "") + (d.Speed >= 1024 ? $"  ·  {FormatBytes((long)d.Speed)}/s" : "");
        return $"{d.Source}  ·  {state}  ·  {FormatBytes(d.Done)} {AppTexts.T("de")} {FormatBytes(d.Total)}  ·  {(int)Math.Round(d.Fraction * 100)}%"
               + (d.Speed >= 1024 ? $"  ·  {FormatBytes((long)d.Speed)}/s" : "")
               + (d.EtaSeconds > 0 ? $"  ·  {TimeLeft(d.EtaSeconds)}" : d.Speed >= 1024 && d.Total > d.Done ? $"  ·  {TimeLeft((d.Total - d.Done) / d.Speed)}" : "");
    }
}
