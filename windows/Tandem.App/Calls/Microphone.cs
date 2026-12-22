using System.Runtime.InteropServices;

namespace Tandem.App.Calls;

/// <summary>
/// The microphone Windows uses for calls. Laptops have a mute key that's easy to hit and easy to
/// forget, and then the caller hears nothing although everything else works.
/// </summary>
internal static class Microphone
{
    private const int Capture = 1;
    private const int Communications = 2;

    public enum Status { Ok, Muted, Missing }

    public static Status Check()
    {
        try
        {
            if (Volume() is not { } volume) return Status.Missing;
            Marshal.ThrowExceptionForHR(volume.GetMute(out var muted));
            Marshal.ThrowExceptionForHR(volume.GetMasterVolumeLevelScalar(out var level));
            return muted || level < 0.01f ? Status.Muted : Status.Ok;
        }
        catch (Exception e) when (e is COMException or InvalidCastException)
        {
            return Status.Ok; // can't tell; don't warn about nothing
        }
    }

    /// <summary>Only when the user asks for it.</summary>
    public static void Unmute()
    {
        if (Volume() is not { } volume) return;
        var context = Guid.Empty;
        Marshal.ThrowExceptionForHR(volume.SetMute(false, ref context));
        Marshal.ThrowExceptionForHR(volume.GetMasterVolumeLevelScalar(out var level));
        if (level < 0.01f) Marshal.ThrowExceptionForHR(volume.SetMasterVolumeLevelScalar(0.7f, ref context));
    }

    private static IAudioEndpointVolume? Volume()
    {
        var devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        if (devices.GetDefaultAudioEndpoint(Capture, Communications, out var device) != 0) return null;
        var iid = typeof(IAudioEndpointVolume).GUID;
        Marshal.ThrowExceptionForHR(device.Activate(ref iid, 23, IntPtr.Zero, out var volume));
        return (IAudioEndpointVolume)volume;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator;

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints();
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    }

    // Only the methods up to GetMute; the order is the vtable's.
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    private interface IAudioEndpointVolume
    {
        void RegisterControlChangeNotify();
        void UnregisterControlChangeNotify();
        void GetChannelCount();
        void SetMasterVolumeLevel();
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
        void GetMasterVolumeLevel();
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        void SetChannelVolumeLevel();
        void SetChannelVolumeLevelScalar();
        void GetChannelVolumeLevel();
        void GetChannelVolumeLevelScalar();
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
