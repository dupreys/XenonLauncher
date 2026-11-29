using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace XenonLauncher.App;

/// <summary>Windows volume and output device (Core Audio through NAudio; the default device is switched with the same call the Windows sound settings use).</summary>
internal static class SystemAudio
{
    public sealed record Output(string Id, string Name, bool IsDefault);

    public static float? GetVolume()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return device.AudioEndpointVolume.MasterVolumeLevelScalar;
        }
        catch (Exception) { return null; }
    }

    public static bool IsMuted()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return device.AudioEndpointVolume.Mute;
        }
        catch (Exception) { return false; }
    }

    public static void SetVolume(float level)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            device.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(level, 0f, 1f);
            if (level > 0f && device.AudioEndpointVolume.Mute) device.AudioEndpointVolume.Mute = false;
        }
        catch (Exception) { }
    }

    public static void SetMuted(bool muted)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            device.AudioEndpointVolume.Mute = muted;
        }
        catch (Exception) { }
    }

    public static List<Output> Outputs()
    {
        var list = new List<Output>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            string? current = null;
            try { using var d = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia); current = d.ID; }
            catch (Exception) { }
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (device) list.Add(new Output(device.ID, device.FriendlyName, device.ID == current));
            }
        }
        catch (Exception) { }
        return list;
    }

    /// <summary>Makes this device the default for games, media and calls. False when Windows refuses.</summary>
    public static bool SetDefault(string deviceId)
    {
        try
        {
            var config = (IPolicyConfig)new PolicyConfigClient();
            for (var role = 0; role < 3; role++) config.SetDefaultEndpoint(deviceId, role); // console, multimedia, communications
            return true;
        }
        catch (Exception) { return false; }
    }

    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClient { }

    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr format);
        [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, int isDefault, IntPtr format);
        [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr endpointFormat, IntPtr mixFormat);
        [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, int isDefault, IntPtr defaultPeriod, IntPtr minimumPeriod);
        [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr period);
        [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr mode);
        [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr mode);
        [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, int fx, IntPtr key, IntPtr value);
        [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, int fx, IntPtr key, IntPtr value);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
        [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, int visible);
    }
}
