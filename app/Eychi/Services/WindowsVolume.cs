using System.Runtime.InteropServices;
namespace Eychi.Services;

/// <summary>The default speaker through Windows Core Audio. The method order in these interfaces is the COM layout: do not reorder.</summary>
public sealed class WindowsVolume : IVolume
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class Enumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDeviceEnumerator
    {
        void EnumAudioEndpoints(int flow, int state, out IntPtr devices);
        void GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        void Activate(ref Guid iid, int context, IntPtr args, [MarshalAs(UnmanagedType.IUnknown)] out object endpoint);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEndpointVolume
    {
        void RegisterControlChangeNotify(IntPtr n);
        void UnregisterControlChangeNotify(IntPtr n);
        void GetChannelCount(out int count);
        void SetMasterVolumeLevel(float db, ref Guid context);
        void SetMasterVolumeLevelScalar(float level, ref Guid context);
        void GetMasterVolumeLevel(out float db);
        void GetMasterVolumeLevelScalar(out float level);
        void SetChannelVolumeLevel(int channel, float db, ref Guid context);
        void SetChannelVolumeLevelScalar(int channel, float level, ref Guid context);
        void GetChannelVolumeLevel(int channel, out float db);
        void GetChannelVolumeLevelScalar(int channel, out float level);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    // opened for each use: the default speaker changes when headphones are plugged in
    private static IEndpointVolume Endpoint()
    {
        ((IDeviceEnumerator)new Enumerator()).GetDefaultAudioEndpoint(0 /* render */, 1 /* multimedia */, out var device);
        var iid = typeof(IEndpointVolume).GUID;
        device.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out var endpoint);
        return (IEndpointVolume)endpoint;
    }

    public int Level
    {
        get { Endpoint().GetMasterVolumeLevelScalar(out var v); return (int)Math.Round(v * 100); }
        set { var none = Guid.Empty; Endpoint().SetMasterVolumeLevelScalar(Math.Clamp(value, 0, 100) / 100f, ref none); }
    }

    public bool Muted
    {
        get { Endpoint().GetMute(out var m); return m; }
        set { var none = Guid.Empty; Endpoint().SetMute(value, ref none); }
    }
}
