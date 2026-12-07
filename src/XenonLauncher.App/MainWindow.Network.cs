using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace XenonLauncher.App;

// Network button next to the profile: wired connection status, and the Wi-Fi networks (connect / disconnect).
public partial class MainWindow
{
    private bool _netBusy;
    private int _netVersion;

    private void OnNetworkClick(object sender, RoutedEventArgs e) => TogglePanel("Network");

    private void OnNetRefreshClick(object sender, RoutedEventArgs e) => _ = RefreshNetworkAsync();

    private void FocusNetwork()
    {
        var first = NetList.Children.OfType<Button>().FirstOrDefault();
        (first ?? (NetRefresh.Visibility == Visibility.Visible ? NetRefresh : ProfileButton)).Focus();
    }

    private async Task RefreshNetworkAsync()
    {
        var version = ++_netVersion;
        NetNote.Text = "Procurando redes…";
        NetNote.Visibility = Visibility.Visible;
        NetList.Children.Clear();

        var status = await Task.Run(SystemNetwork.ReadStatus);
        if (version != _netVersion || _panel != "Network") return;
        NetWired.Visibility = status.WiredName is null ? Visibility.Collapsed : Visibility.Visible;
        NetWiredText.Text = status.WiredName is null ? "" : $"{status.WiredName} · conectado";
        NetworkIcon.Data = (Geometry)FindResource(status.WiredName is not null ? "IcoWired" : "IcoWifi");
        NetRefresh.Visibility = status.HasWifiAdapter ? Visibility.Visible : Visibility.Collapsed;
        if (!status.HasWifiAdapter)
        {
            NetNote.Text = status.WiredName is null ? "Sem conexão de rede." : "Este computador não tem Wi-Fi.";
            if (NetRefresh.IsKeyboardFocused || NetRefresh.Visibility != Visibility.Visible) ProfileButton.Focus();
            return;
        }
        NetWifiTitle.Text = status.Ssid is null ? "Wi-Fi · atualizar redes" : $"Wi-Fi · conectado a {status.Ssid}";

        var networks = await Task.Run(() => SystemNetwork.Scan(status.Ssid));
        if (version != _netVersion || _panel != "Network") return;
        NetList.Children.Clear();
        NetNote.Visibility = networks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        NetNote.Text = "Nenhuma rede encontrada. O Wi-Fi pode estar desligado.";
        foreach (var network in networks) NetList.Children.Add(MakeWifiRow(network));
    }

    private Button MakeWifiRow(SystemNetwork.Wifi network)
    {
        var row = new Grid { Margin = new Thickness(10, 10, 10, 10) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new TextBlock { Text = "", Style = (Style)FindResource("Icon"), FontSize = 24, Width = 44 });

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = network.Ssid, FontSize = 22, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 360 });
        var detail = network.Connected ? "Conectado · A desconecta" : network.Saved ? "Salva" : network.Secured ? "Protegida · senha no Windows" : "Aberta";
        text.Children.Add(new TextBlock
        {
            Text = detail, FontSize = 15,
            Foreground = network.Connected ? new SolidColorBrush(Color.FromRgb(0xA5, 0xE8, 0xB8)) : (Brush)FindResource("TextMuted"),
        });
        Grid.SetColumn(text, 1);
        row.Children.Add(text);

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (network.Secured) right.Children.Add(new TextBlock { Text = "", Style = (Style)FindResource("Icon"), FontSize = 18, Margin = new Thickness(0, 0, 10, 0), Foreground = (Brush)FindResource("TextSoft") });
        right.Children.Add(new TextBlock { Text = network.Signal > 0 ? network.Signal + "%" : "", FontSize = 18, Foreground = (Brush)FindResource("TextSoft") });
        Grid.SetColumn(right, 2);
        row.Children.Add(right);

        var button = new Button { Style = (Style)FindResource("GameRow"), Content = row };
        System.Windows.Automation.AutomationProperties.SetName(button, network.Ssid);
        button.Click += async (_, _) => await OnWifiClickAsync(network);
        return button;
    }

    private async Task OnWifiClickAsync(SystemNetwork.Wifi network)
    {
        if (_netBusy) return;
        if (!network.Connected && !network.Saved && network.Secured)
        {
            // A new protected network needs its password: Windows asks for it in its own network list.
            Say("Digite a senha na lista de redes do Windows.");
            try { Process.Start(new ProcessStartInfo("ms-availablenetworks:") { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { Say("Não consegui abrir a lista de redes do Windows."); }
            return;
        }
        _netBusy = true;
        try
        {
            if (network.Connected)
            {
                Say($"Desconectando de {network.Ssid}…");
                await Task.Run(SystemNetwork.Disconnect);
                await Task.Delay(1000);
            }
            else
            {
                Say($"Conectando a {network.Ssid}…");
                var started = await Task.Run(() => SystemNetwork.Connect(network));
                if (!started) { Say($"Não consegui conectar a {network.Ssid}."); return; }
                await Task.Delay(3500);
            }
            if (_panel != "Network") return;
            await RefreshNetworkAsync();
            FocusNetwork();
        }
        finally { _netBusy = false; }
    }
}
