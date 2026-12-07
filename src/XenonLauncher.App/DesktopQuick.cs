using XenonLauncher.Core;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace XenonLauncher.App;

// Desktop mode: the Audio and Network buttons of the top bar. Each opens a small flyout under the button.
public partial class DesktopWindow
{
    private Popup? _quick;
    private bool _netBusy;
    private int _netVersion;

    private static Brush FlyoutBack => new SolidColorBrush(DesktopTheme.IsLight() ? Color.FromRgb(0xF9, 0xF9, 0xF9) : Color.FromRgb(0x2B, 0x2B, 0x2B));

    private (Popup Popup, StackPanel Body) OpenFlyout(FrameworkElement target, double width)
    {
        if (_quick is not null) _quick.IsOpen = false;
        var body = new StackPanel { Width = width };
        var border = new Border
        {
            Background = FlyoutBack, BorderBrush = (Brush)FindResource("DStroke"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12), Margin = new Thickness(12), Child = body,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Opacity = 0.35 },
        };
        var popup = new Popup { PlacementTarget = target, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, Child = border, IsOpen = true };
        _quick = popup;
        return (popup, body);
    }

    private TextBlock FlyText(string text, double size = 14, bool soft = false, FontWeight? weight = null)
    {
        var block = new TextBlock { Text = AppTexts.T(text), FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = weight ?? FontWeights.Normal };
        block.SetResourceReference(TextBlock.ForegroundProperty, soft ? "DTextSoft" : "DText");
        return block;
    }

    private Button FlyButton(string icon, string text, string? detail, bool checkedMark, Action click)
    {
        var grid = new Grid { Margin = new Thickness(4, 6, 4, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var ico = new TextBlock { Text = icon, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 16, VerticalAlignment = VerticalAlignment.Center };
        ico.SetResourceReference(TextBlock.ForegroundProperty, "DText");
        grid.Children.Add(ico);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(FlyText(text));
        if (detail is not null) texts.Children.Add(FlyText(detail, 12, true));
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);
        if (checkedMark)
        {
            var mark = new TextBlock { Text = "", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
            mark.SetResourceReference(TextBlock.ForegroundProperty, "DAccent");
            Grid.SetColumn(mark, 2);
            grid.Children.Add(mark);
        }
        var button = new Button { Style = (Style)FindResource("DCmd"), Content = grid, HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 1, 0, 1), Height = double.NaN, MinHeight = 36 };
        button.Click += (_, _) => click();
        return button;
    }

    // ---- Audio -----------------------------------------------------------------------------------------------------------

    private void OnAudioClick(object sender, RoutedEventArgs e)
    {
        var (_, body) = OpenFlyout(AudioButton, 330);
        body.Children.Add(FlyText("Áudio", 16, false, FontWeights.SemiBold));
        FillAudio(body);
    }

    private void FillAudio(StackPanel body)
    {
        while (body.Children.Count > 1) body.Children.RemoveAt(1);
        var level = SystemAudio.GetVolume() ?? 0f;
        var muted = SystemAudio.IsMuted();

        var row = new Grid { Margin = new Thickness(0, 10, 0, 6) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        var mute = new Button { Style = (Style)FindResource("DCmd"), Padding = new Thickness(8, 0, 8, 0), ToolTip = AppTexts.T(muted ? "Ativar o som" : "Silenciar"), Content = new TextBlock { Text = muted || level <= 0 ? "" : "", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 17 } };
        var volumeText = FlyText(muted ? AppTexts.T("Mudo") : $"{(int)Math.Round(level * 100)}%", 13, true);
        volumeText.TextAlignment = TextAlignment.Right;
        volumeText.VerticalAlignment = VerticalAlignment.Center;
        var slider = new Slider { Minimum = 0, Maximum = 100, Value = Math.Round(level * 100), SmallChange = 2, LargeChange = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
        slider.ValueChanged += (_, args) =>
        {
            SystemAudio.SetVolume((float)(args.NewValue / 100.0));
            volumeText.Text = SystemAudio.IsMuted() ? AppTexts.T("Mudo") : $"{(int)Math.Round(args.NewValue)}%";
        };
        mute.Click += (_, _) => { SystemAudio.SetMuted(!SystemAudio.IsMuted()); FillAudio(body); };
        Grid.SetColumn(slider, 1); Grid.SetColumn(volumeText, 2);
        row.Children.Add(mute); row.Children.Add(slider); row.Children.Add(volumeText);
        body.Children.Add(row);

        body.Children.Add(FlyText("Saída de áudio", 12, true));
        var outputs = SystemAudio.Outputs();
        if (outputs.Count == 0) body.Children.Add(FlyText("Nenhuma saída de áudio encontrada.", 13, true));
        foreach (var output in outputs)
        {
            var o = output;
            body.Children.Add(FlyButton("", o.Name, null, o.IsDefault, () => { SystemAudio.SetDefault(o.Id); FillAudio(body); }));
        }
        body.Children.Add(FlyButton("", "Parear fones Bluetooth", null, false, () =>
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { StatusText.Text = AppTexts.T("Não consegui abrir as configurações do Windows."); }
        }));
    }

    // ---- Network ---------------------------------------------------------------------------------------------------------

    private void OnNetworkClick(object sender, RoutedEventArgs e)
    {
        var (_, body) = OpenFlyout(NetworkButton, 340);
        body.Children.Add(FlyText("Rede", 16, false, FontWeights.SemiBold));
        _ = FillNetworkAsync(body);
    }

    private async Task FillNetworkAsync(StackPanel body)
    {
        var version = ++_netVersion;
        while (body.Children.Count > 1) body.Children.RemoveAt(1);
        var note = FlyText("Procurando redes…", 13, true);
        note.Margin = new Thickness(0, 10, 0, 0);
        body.Children.Add(note);

        var status = await Task.Run(SystemNetwork.ReadStatus);
        if (version != _netVersion || _quick is not { IsOpen: true }) return;
        NetworkIcon.Text = status.WiredName is not null ? "" : "";
        body.Children.Remove(note);
        if (status.WiredName is not null) body.Children.Add(FlyButton("", status.WiredName, AppTexts.T("conectado"), true, () => { }));
        if (!status.HasWifiAdapter)
        {
            body.Children.Add(FlyText(status.WiredName is null ? "Sem conexão de rede." : "Este computador não tem Wi-Fi.", 13, true));
            return;
        }
        body.Children.Add(FlyText(status.Ssid is null ? "Wi-Fi" : AppTexts.T("Wi-Fi · conectado a ") + status.Ssid, 12, true));
        var scanning = FlyText("Procurando redes…", 13, true);
        body.Children.Add(scanning);

        var networks = await Task.Run(() => SystemNetwork.Scan(status.Ssid));
        if (version != _netVersion || _quick is not { IsOpen: true }) return;
        body.Children.Remove(scanning);
        if (networks.Count == 0) body.Children.Add(FlyText("Nenhuma rede encontrada. O Wi-Fi pode estar desligado.", 13, true));
        var list = new StackPanel();
        foreach (var network in networks.Take(12))
        {
            var n = network;
            var detail = n.Connected ? AppTexts.T("Conectado · clique para desconectar") : n.Saved ? AppTexts.T("Salva") : n.Secured ? AppTexts.T("Protegida · senha no Windows") : AppTexts.T("Aberta");
            list.Children.Add(FlyButton(n.Secured ? "" : "", n.Ssid, detail + (n.Signal > 0 ? " · " + n.Signal + "%" : ""), n.Connected, () => _ = OnWifiClickAsync(n, body)));
        }
        body.Children.Add(new ScrollViewer { Content = list, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        body.Children.Add(FlyButton("", "Atualizar redes", null, false, () => _ = FillNetworkAsync(body)));
    }

    private async Task OnWifiClickAsync(SystemNetwork.Wifi network, StackPanel body)
    {
        if (_netBusy) return;
        if (!network.Connected && !network.Saved && network.Secured)
        {
            StatusText.Text = AppTexts.T("Digite a senha na lista de redes do Windows.");
            try { Process.Start(new ProcessStartInfo("ms-availablenetworks:") { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { StatusText.Text = AppTexts.T("Não consegui abrir a lista de redes do Windows."); }
            return;
        }
        _netBusy = true;
        try
        {
            if (network.Connected)
            {
                StatusText.Text = AppTexts.T("Desconectando de ") + network.Ssid + "…";
                await Task.Run(SystemNetwork.Disconnect);
                await Task.Delay(1000);
            }
            else
            {
                StatusText.Text = AppTexts.T("Conectando a ") + network.Ssid + "…";
                var started = await Task.Run(() => SystemNetwork.Connect(network));
                if (!started) { StatusText.Text = AppTexts.T("Não consegui conectar a ") + network.Ssid + "."; return; }
                await Task.Delay(3500);
            }
            StatusText.Text = "";
            if (_quick is { IsOpen: true }) await FillNetworkAsync(body);
        }
        finally { _netBusy = false; }
    }
}
