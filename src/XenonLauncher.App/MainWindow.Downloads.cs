using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using XenonLauncher.Core;

namespace XenonLauncher.App;

// Downloads, full-screen mode: the top-bar button, the profile row and the panel. The downloads themselves (Epic, GOG, Steam) are run and
// followed by App.Downloads, which both modes share.
public partial class MainWindow : IDownloadHost
{
    private string _dlSignature = "";
    private readonly Dictionary<string, (ProgressBar Bar, TextBlock Detail)> _dlRows = new();

    // ---- The download center talks to this window through here ----------------------------------------------------

    LibraryService IDownloadHost.Library => _library;
    Window? IDownloadHost.DialogOwner => this;
    bool IDownloadHost.HostActive => IsActive;
    void IDownloadHost.Say(string text) => Say(text);
    void IDownloadHost.Notify(string title, string text) { _notes.Add(title, text, ""); UpdateBell(); }

    async Task IDownloadHost.RefreshLibraryAsync()
    {
        while (_refreshing) await Task.Delay(100);
        await RefreshAsync();
    }

    private void StartDownloadWatch()
    {
        App.Downloads.Changed += OnDownloadsChanged;
        Closed += (_, _) => { App.Downloads.Changed -= OnDownloadsChanged; App.Downloads.Detach(this); };
        App.Downloads.Attach(this);
        UpdateDownloadsUi();
    }

    private void OnDownloadsChanged() => UpdateDownloadsUi(throttle: false);

    private static string Percent(double fraction) => $"{(int)Math.Round(fraction * 100)}%";

    /// <summary>The top-bar button and the profile row follow the list; the panel (when open) is refreshed.</summary>
    private void UpdateDownloadsUi(bool throttle = false)
    {
        var list = App.Downloads.Current();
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

    private void RefreshDownloadsPanel(List<DownloadEntry> list)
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

    private static void FillRow(ProgressBar bar, TextBlock detail, DownloadEntry d)
    {
        bar.Visibility = d.Indeterminate ? Visibility.Collapsed : Visibility.Visible;
        bar.Value = d.Fraction;
        detail.Text = DownloadCenter.Describe(d);
    }

    private Border MakeDownloadCard(DownloadEntry d)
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
        Button Make(string text, string tag, bool enabled = true)
        {
            var b = new Button { Style = (Style)FindResource("ToolButton"), Content = text, Tag = tag, Height = 46, FontSize = 18, Margin = new Thickness(0, 0, 12, 0), IsEnabled = enabled };
            b.Click += OnDownloadAction;
            buttons.Children.Add(b);
            return b;
        }

        if (d.Kind == "steam") Make("Pausar ou cancelar na Steam", "steam:open");
        else if (d.Kind == "queue")
        {
            Make("Subir", d.Key + ":up", d.QueueIndex > 0);
            Make("Descer", d.Key + ":down", d.QueueIndex < d.QueueCount - 1);
            Make("Remover", d.Key + ":remove");
        }
        else
        {
            if (d.Kind == "epic" || d.CanPause || d.Paused) Make(d.Paused ? "Retomar" : "Pausar", d.Kind + ":pause", d.CanPause);
            Make("Cancelar", d.Kind + ":cancel");
        }
        stack.Children.Add(buttons);
        return new Border { Background = (Brush)FindResource("Surface"), CornerRadius = new CornerRadius(20), Padding = new Thickness(22, 18, 22, 16), Margin = new Thickness(0, 0, 0, 12), Child = stack };
    }

    private void OnDownloadAction(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        var parts = tag.Split(':');
        switch (parts[^1])
        {
            case "pause": App.Downloads.TogglePause(parts[0]); break;
            case "cancel": App.Downloads.Cancel(parts[0]); break;
            case "open": App.Downloads.OpenSteamDownloads(); break;
            case "up" or "down" or "remove" when parts[0] == "queue" && int.TryParse(parts[1], out var qid):
                if (parts[^1] == "remove") App.Downloads.RemoveQueued(qid); else App.Downloads.MoveQueued(qid, parts[^1] == "up" ? -1 : 1);
                break;
        }
    }
}
