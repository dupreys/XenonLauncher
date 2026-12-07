using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using XenonLauncher.Core;

namespace XenonLauncher.App;

// Desktop mode, "Downloads": the page that lists what App.Downloads runs and follows (Epic, GOG, Steam), with pause / resume / cancel.
// The downloads themselves are shared with the full-screen mode.
public partial class DesktopWindow : IDownloadHost
{
    private string _dlSignature = "";
    private readonly Dictionary<string, (ProgressBar Bar, TextBlock Detail)> _dlRows = new();

    // ---- The download center talks to this window through here ----------------------------------------------------

    LibraryService IDownloadHost.Library => _library;
    Window? IDownloadHost.DialogOwner => this;
    bool IDownloadHost.HostActive => IsActive;
    void IDownloadHost.Say(string text) => Say(text);
    void IDownloadHost.Notify(string title, string text) => Say(text);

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
    }

    private void Say(string text) => StatusText.Text = text;

    private void OnDownloadsChanged()
    {
        var list = App.Downloads.Current();
        if (_navCounts.TryGetValue("Downloads", out var box)) box.Text = list.Count == 0 ? "" : list.Count.ToString(CultureInfo.CurrentCulture);
        if (_nav == "Downloads") RenderDownloads(list);
    }

    // ---- Page -------------------------------------------------------------------------------------------------------

    private void ShowDownloadsPage()
    {
        PageContent.Children.Clear(); // the page is shared with Estatísticas, Loja, etc.: never leave their content behind
        _dlRows.Clear();
        _dlSignature = "\0";
        RenderDownloads(App.Downloads.Current());
        _ = App.Downloads.PollSteamAsync();
    }

    private void RenderDownloads(List<DownloadEntry> list)
    {
        var signature = string.Join("|", list.Select(d => d.Key + ":" + d.State));
        if (signature == _dlSignature && _dlRows.Count == list.Count)
        {
            foreach (var d in list)
                if (_dlRows.TryGetValue(d.Key, out var row)) FillDownloadRow(row.Bar, row.Detail, d);
            return;
        }
        _dlSignature = signature;
        _dlRows.Clear();
        PageContent.Children.Clear();
        if (list.Count == 0)
        {
            var empty = new TextBlock { Text = AppTexts.T("Nenhum download em andamento. Instale um jogo da Epic, da GOG ou da Steam e ele aparece aqui."), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "DTextSoft");
            PageContent.Children.Add(empty);
            return;
        }
        foreach (var d in list) PageContent.Children.Add(MakeDownloadCard(d));
    }

    private Border MakeDownloadCard(DownloadEntry d)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = d.Name, FontSize = 16, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var detail = new TextBlock { Margin = new Thickness(0, 4, 0, 8), TextTrimming = TextTrimming.CharacterEllipsis };
        detail.SetResourceReference(TextBlock.ForegroundProperty, "DTextSoft");
        stack.Children.Add(detail);
        var bar = new ProgressBar { Height = 6, Maximum = 1, Margin = new Thickness(0, 0, 0, 12) };
        if (TryFindResource("DProgress") is Style barStyle) bar.Style = barStyle;
        stack.Children.Add(bar);
        FillDownloadRow(bar, detail, d);
        _dlRows[d.Key] = (bar, detail);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        Button Make(string text, string tag, bool enabled = true)
        {
            var b = new Button { Content = AppTexts.T(text), Tag = tag, MinWidth = 96, Height = 32, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(14, 0, 14, 0), IsEnabled = enabled };
            if (TryFindResource("DOutlineButton") is Style style) b.Style = style;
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
        var card = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 14, 16, 14), Margin = new Thickness(0, 0, 0, 10), Child = stack };
        card.SetResourceReference(Border.BackgroundProperty, "DHover");
        return card;
    }

    private static void FillDownloadRow(ProgressBar bar, TextBlock detail, DownloadEntry d)
    {
        bar.Visibility = d.Indeterminate ? Visibility.Collapsed : Visibility.Visible;
        bar.Value = d.Fraction;
        detail.Text = DownloadCenter.Describe(d);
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

    // ---- Install / update buttons -----------------------------------------------------------------------------------

    /// <summary>Epic and GOG download here (and the Downloads page opens); Steam installs from its own client.</summary>
    private void InstallHere(GameCard card)
    {
        App.Downloads.Install(card);
        if (card.Game.Source is "Epic" or "GOG") SelectNav("Downloads");
    }

    private void UpdateHere(GameCard card)
    {
        App.Downloads.Update(card);
        SelectNav("Downloads");
    }
}
