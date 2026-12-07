using System.Diagnostics;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;

namespace XenonLauncher.App;

/// <summary>Cable and Wi-Fi state, and Wi-Fi scan / connect / disconnect through Windows' own netsh tool (no passwords are handled here).</summary>
internal static class SystemNetwork
{
    public sealed record Wifi(string Ssid, int Signal, bool Secured, bool Saved, bool Connected);
    public sealed record Status(string? WiredName, bool HasWifiAdapter, bool WifiUp, string? Ssid);

    public static Status ReadStatus()
    {
        string? wired = null;
        var hasWifi = false;
        var wifiUp = false;
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                {
                    hasWifi = true;
                    if (nic.OperationalStatus == OperationalStatus.Up) wifiUp = true;
                    continue;
                }
                if (nic.NetworkInterfaceType is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.Ethernet3Megabit or NetworkInterfaceType.FastEthernetT or NetworkInterfaceType.FastEthernetFx)) continue;
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                var text = nic.Description + " " + nic.Name;
                if (new[] { "virtual", "vmware", "hyper-v", "vbox", "bluetooth", "tap-", "vethernet", "loopback", "wsl" }.Any(v => text.Contains(v, StringComparison.OrdinalIgnoreCase))) continue;
                var gateway = nic.GetIPProperties().GatewayAddresses.Any(g => !g.Address.Equals(System.Net.IPAddress.Any));
                if (gateway) wired ??= nic.Name;
            }
        }
        catch (Exception) { }
        string? ssid = null;
        if (hasWifi && wifiUp)
        {
            var match = Regex.Match(Netsh("wlan show interfaces"), @"^\s*SSID\s*:\s*(.+?)\s*$", RegexOptions.Multiline);
            if (match.Success) ssid = match.Groups[1].Value;
        }
        return new Status(wired, hasWifi, wifiUp, ssid);
    }

    public static List<Wifi> Scan(string? connected)
    {
        var saved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in Regex.Matches(Netsh("wlan show profiles"), @"^\s*([^:\r\n]*(?:erfil|rofile)[^:\r\n]*):\s*(.+?)\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
            saved.Add(match.Groups[2].Value);

        var found = new Dictionary<string, Wifi>(StringComparer.OrdinalIgnoreCase);
        string? name = null;
        var secured = true;
        var keyLines = 0;
        var signal = 0;
        void Commit()
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            var wifi = new Wifi(name, signal, secured, saved.Contains(name), connected is not null && name.Equals(connected, StringComparison.OrdinalIgnoreCase));
            if (!found.TryGetValue(name, out var old) || old.Signal < wifi.Signal) found[name] = wifi;
        }
        foreach (var raw in Netsh("wlan show networks mode=bssid").Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var header = Regex.Match(line, @"^\s*SSID\s+\d+\s*:\s*(.*)$");
            if (header.Success) { Commit(); name = header.Groups[1].Value.Trim(); keyLines = 0; signal = 0; secured = true; continue; }
            if (name is null || !line.Contains(':')) continue;
            keyLines++;
            if (keyLines == 2) secured = !Regex.IsMatch(line, @":\s*(open|abert)", RegexOptions.IgnoreCase); // 1 = network type, 2 = authentication
            var percent = Regex.Match(line, @"(\d+)\s*%");
            if (percent.Success && signal == 0) signal = int.Parse(percent.Groups[1].Value, CultureInfo.InvariantCulture);
        }
        Commit();
        return found.Values.OrderByDescending(w => w.Connected).ThenByDescending(w => w.Signal).ToList();
    }

    /// <summary>Connects to a network that already has a profile, or to an open one (a profile is made for it).</summary>
    public static bool Connect(Wifi network)
    {
        if (!network.Saved)
        {
            if (network.Secured) return false;
            var xml = "<?xml version=\"1.0\"?><WLANProfile xmlns=\"http://www.microsoft.com/networking/WLAN/profile/v1\"><name>" + SecurityElement.Escape(network.Ssid) +
                "</name><SSIDConfig><SSID><name>" + SecurityElement.Escape(network.Ssid) + "</name></SSID></SSIDConfig><connectionType>ESS</connectionType><connectionMode>manual</connectionMode>" +
                "<MSM><security><authEncryption><authentication>open</authentication><encryption>none</encryption><useOneX>false</useOneX></authEncryption></security></MSM></WLANProfile>";
            var file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "xenon-wifi-" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                System.IO.File.WriteAllText(file, xml, new UTF8Encoding(false));
                Netsh($"wlan add profile filename=\"{file}\"");
            }
            finally { try { System.IO.File.Delete(file); } catch (Exception) { } }
        }
        var answer = Netsh($"wlan connect name=\"{network.Ssid.Replace("\"", "")}\"");
        return !answer.Contains("rror", StringComparison.OrdinalIgnoreCase) && !answer.Contains("erro", StringComparison.OrdinalIgnoreCase);
    }

    public static void Disconnect() => Netsh("wlan disconnect");

    private static bool _encodings;

    private static string Netsh(string arguments)
    {
        try
        {
            if (!_encodings) { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); _encodings = true; }
            var oem = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
            using var process = Process.Start(new ProcessStartInfo("netsh", arguments)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = oem,
            });
            if (process is null) return "";
            var output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(8000)) { try { process.Kill(); } catch (Exception) { } }
            return output;
        }
        catch (Exception) { return ""; }
    }
}
