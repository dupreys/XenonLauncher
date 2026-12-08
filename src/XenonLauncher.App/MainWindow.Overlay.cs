using System.Windows;
using XenonLauncher.Core;

namespace XenonLauncher.App;

// The performance overlay (FPS, CPU, GPU, RAM, battery) over the game in front. Styles: Settings > Overlay de desempenho.
public partial class MainWindow
{
    private PerfOverlay? _perf;
    private string? _perfFolder;
    private void OnPerfUpdated(PerfSampler.Snapshot snap) => Dispatcher.BeginInvoke(new Action(() => _perf?.Update(snap)));

    private static readonly (string Id, string Name)[] OverlayStyles = { ("off", "Desligado"), ("minimal", "Mínimo"), ("row", "Em linha"), ("compact", "Compacto"), ("full", "Completo") };
    private static readonly (string Id, string Name)[] OverlayPositions = { ("top-left", "Canto superior esquerdo"), ("top", "Topo, ao centro"), ("top-right", "Canto superior direito"), ("bottom-left", "Canto inferior esquerdo"), ("bottom-right", "Canto inferior direito") };
    private static readonly (string Id, string Name)[] OverlaySizes = { ("S", "Pequeno"), ("M", "Médio"), ("L", "Grande") };

    private static string NameOf((string Id, string Name)[] list, string id) => list.FirstOrDefault(x => x.Id == id).Name ?? id;

    private static string Next((string Id, string Name)[] list, string id)
    {
        var i = Array.FindIndex(list, x => x.Id == id);
        return list[(i + 1) % list.Length].Id;
    }

    /// <summary>Shows the overlay while a game (not an app) is in front and no menu is open; hides it, and stops reading, otherwise.</summary>
    private void UpdatePerfOverlay()
    {
        var style = Cfg.OverlayStyle;
        var run = _frontRun is { IsApp: false, Suspended: false } r ? r : null;
        var show = style != "off" && run is not null && !InGameOpen && _igOverlay is null && !SplashActive;
        if (!show)
        {
            if (_perf is { IsVisible: true }) _perf.Hide();
            if (_perfFolder is not null) { PerfSampler.Stop(); _perfFolder = null; }
            return;
        }
        if (_perf is null)
        {
            _perf = new PerfOverlay();
            PerfSampler.Updated += OnPerfUpdated;
        }
        _perf.Apply(style, Cfg.OverlayPos, Cfg.OverlaySize);
        if (_perfFolder != run!.Folder)
        {
            if (_perfFolder is not null) PerfSampler.Stop();
            _perfFolder = run.Folder;
            PerfSampler.Start(run.Folder);
        }
        if (!_perf.IsVisible)
        {
            try { _perf.Show(); } catch (InvalidOperationException) { }
        }
    }

    private void CloseOverlay()
    {
        PerfSampler.Updated -= OnPerfUpdated;
        PerfSampler.Stop();
        _perfFolder = null;
        try { _perf?.Close(); } catch (InvalidOperationException) { }
        _perf = null;
    }
}
