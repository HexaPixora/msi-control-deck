using System.Runtime.InteropServices;

namespace ControlDeck.App;

/// <summary>
/// Mute state of the default Windows microphone and speaker through Core Audio
/// (IAudioEndpointVolume), as MSI's broker does for the mic key. Runs as the
/// signed-in user; no driver or firmware involved.
/// </summary>
internal static class AudioMute
{
    private const int Render = 0;
    private const int Capture = 1;
    private const int Console = 0;
    private const int ClsctxAll = 0x17;

    /// <summary>Null when there is no such device (none plugged in, or disabled).</summary>
    public static bool? MicMuted => Get(Capture);

    public static bool? SpeakerMuted => Get(Render);

    /// <summary>Flips the default microphone's mute. Returns the new state, or null when there is no microphone.</summary>
    public static bool? ToggleMic()
    {
        var volume = Endpoint(Capture);
        if (volume is null)
        {
            return null;
        }

        try
        {
            Marshal.ThrowExceptionForHR(volume.GetMute(out var muted));
            var context = Guid.Empty;
            Marshal.ThrowExceptionForHR(volume.SetMute(!muted, ref context));
            Marshal.ThrowExceptionForHR(volume.GetMute(out var now));
            return now;
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            Marshal.ReleaseComObject(volume);
        }
    }

    private static bool? Get(int flow)
    {
        var volume = Endpoint(flow);
        if (volume is null)
        {
            return null;
        }

        try
        {
            return volume.GetMute(out var muted) == 0 ? muted : null;
        }
        finally
        {
            Marshal.ReleaseComObject(volume);
        }
    }

    private static IAudioEndpointVolume? Endpoint(int flow)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            if (enumerator.GetDefaultAudioEndpoint(flow, Console, out device) != 0 || device is null)
            {
                return null;
            }

            var iid = typeof(IAudioEndpointVolume).GUID;
            return device.Activate(ref iid, ClsctxAll, IntPtr.Zero, out var volume) == 0 ? (IAudioEndpointVolume)volume : null;
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            if (device is not null)
            {
                Marshal.ReleaseComObject(device);
            }

            if (enumerator is not null)
            {
                Marshal.ReleaseComObject(enumerator);
            }
        }
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float level, ref Guid context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
        [PreserveSig] int GetMasterVolumeLevel(out float level);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float level, ref Guid context);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float level);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
