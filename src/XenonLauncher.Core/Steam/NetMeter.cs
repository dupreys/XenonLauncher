using System.Net.NetworkInformation;

namespace XenonLauncher.Core.Steam;

/// <summary>
/// Bytes received by the computer's network adapters. Steam keeps the real progress of a download in its own memory and writes
/// the manifest only now and then; while it downloads, almost everything arriving on the network is that download, so the bytes
/// received between two readings are how far it went (the number Steam shows as "Baixando dados").
/// </summary>
public static class NetMeter
{
    public static long TotalReceived()
    {
        long total = 0;
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                total += nic.GetIPStatistics().BytesReceived;
            }
        }
        catch (Exception ex) when (ex is NetworkInformationException or InvalidOperationException or PlatformNotSupportedException) { }
        return total;
    }
}
