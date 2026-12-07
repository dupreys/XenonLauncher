using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace XenonLauncher.App;

// Audio button next to the profile: volume, output device and the Windows page to pair wireless headphones.
public partial class MainWindow
{
    private void OnAudioClick(object sender, RoutedEventArgs e) => TogglePanel("Audio");

    private void RefreshAudio()
    {
        UpdateVolumeUi();
        AudioDevices.Children.Clear();
        var outputs = SystemAudio.Outputs();
        if (outputs.Count == 0)
            AudioDevices.Children.Add(new TextBlock { Text = "Nenhuma saída de áudio encontrada.", FontSize = 20, Foreground = (Brush)FindResource("TextMuted"), Margin = new Thickness(12, 6, 0, 6) });
        foreach (var output in outputs) AudioDevices.Children.Add(MakeOutputRow(output));
    }

    private void UpdateVolumeUi()
    {
        var level = SystemAudio.GetVolume() ?? 0f;
        var muted = SystemAudio.IsMuted();
        VolFillCol.Width = new GridLength(Math.Max(0.001, level), GridUnitType.Star);
        VolRestCol.Width = new GridLength(Math.Max(0.001, 1 - level), GridUnitType.Star);
        VolumeText.Text = muted ? "Mudo" : $"{(int)Math.Round(level * 100)}%";
        var icon = (Geometry)FindResource(muted || level <= 0f ? "IcoMute" : "IcoVolume");
        VolumeIcon.Data = icon;
        AudioIcon.Data = icon;
    }

    private void AdjustVolume(float delta)
    {
        var level = SystemAudio.GetVolume() ?? 0f;
        SystemAudio.SetVolume((float)Math.Round(level + delta, 2));
        UpdateVolumeUi();
    }

    private void OnVolumeClick(object sender, RoutedEventArgs e)
    {
        SystemAudio.SetMuted(!SystemAudio.IsMuted());
        UpdateVolumeUi();
    }

    private Button MakeOutputRow(SystemAudio.Output output)
    {
        var row = new Grid { Margin = new Thickness(10, 10, 10, 10) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new TextBlock { Text = "", Style = (Style)FindResource("Icon"), FontSize = 26, Width = 44 });
        var name = new TextBlock { Text = output.Name, FontSize = 22, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(name, 1);
        row.Children.Add(name);
        if (output.IsDefault)
        {
            var check = new TextBlock { Text = "", Style = (Style)FindResource("Icon"), FontSize = 24, Foreground = new SolidColorBrush(Color.FromRgb(0xA5, 0xE8, 0xB8)) };
            Grid.SetColumn(check, 2);
            row.Children.Add(check);
        }
        var button = new Button { Style = (Style)FindResource("GameRow"), Content = row, Tag = output.Id };
        System.Windows.Automation.AutomationProperties.SetName(button, output.Name);
        button.Click += (_, _) =>
        {
            if (output.IsDefault) return;
            if (!SystemAudio.SetDefault(output.Id)) { Say("Não consegui trocar a saída de áudio."); return; }
            RefreshAudio();
            Dispatcher.BeginInvoke(new Action(() =>
                (AudioDevices.Children.OfType<Button>().FirstOrDefault(b => (string?)b.Tag == output.Id) ?? (UIElement)VolumeRow).Focus()),
                System.Windows.Threading.DispatcherPriority.Loaded);
        };
        return button;
    }

    private void OnBluetoothClick(object sender, RoutedEventArgs e)
    {
        // Pairing wireless headphones is done by Windows itself; once they connect they show up in the list above.
        try { Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { Say("Não consegui abrir o Bluetooth do Windows."); }
    }
}
