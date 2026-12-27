using System.Diagnostics;
using Microsoft.Win32;
using NAudio.Wave;

namespace Eychi.Services;

public sealed record MicDevice(int Index, string Name, int Channels);
public enum MicPermission { Allowed, Denied, Unknown }
public sealed record MicCheck(bool Ok, int DeviceNumber, string? DeviceName, string? ErrorKind, string? Message);

/// <summary>
/// Real Windows microphone discovery, Windows privacy permission check, and settings launcher.
/// Prevents EYCHI from pretending to listen when no microphone exists or Windows blocks access.
/// </summary>
public static class MicDiagnostics
{
    public const int NoDevice = -999;

    public static IReadOnlyList<MicDevice> ListDevices()
    {
        var list = new List<MicDevice>();
        try
        {
            int count = WaveInEvent.DeviceCount;
            for (int i = 0; i < count; i++)
            {
                var caps = WaveInEvent.GetCapabilities(i);
                list.Add(new MicDevice(i, string.IsNullOrWhiteSpace(caps.ProductName) ? $"Mikrofon #{i + 1}" : caps.ProductName.Trim(), caps.Channels));
            }
        }
        catch (Exception ex)
        {
            Diagnostics.Note("mic.log", "device enum failed: " + ex.Message);
        }
        return list;
    }

    public static int ResolveDeviceNumber(string? preferredName, out string? resolvedName)
    {
        var devices = ListDevices();
        if (devices.Count == 0) { resolvedName = null; return NoDevice; }

        if (!string.IsNullOrWhiteSpace(preferredName))
        {
            var match = devices.FirstOrDefault(d => string.Equals(d.Name, preferredName.Trim(), StringComparison.OrdinalIgnoreCase))
                     ?? devices.FirstOrDefault(d => d.Name.Contains(preferredName.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match != null) { resolvedName = match.Name; return match.Index; }
        }

        // Default WaveMapper (-1), display first device name for clear diagnostics
        resolvedName = devices[0].Name;
        return -1;
    }

    public static MicPermission CheckWindowsPermission()
    {
        try
        {
            const string baseKey = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";
            using var root = Registry.CurrentUser.OpenSubKey(baseKey);
            var rootVal = root?.GetValue("Value") as string;
            if (string.Equals(rootVal, "Deny", StringComparison.OrdinalIgnoreCase))
                return MicPermission.Denied;

            using var np = Registry.CurrentUser.OpenSubKey(baseKey + @"\NonPackaged");
            var npVal = np?.GetValue("Value") as string;
            if (string.Equals(npVal, "Deny", StringComparison.OrdinalIgnoreCase))
                return MicPermission.Denied;

            if (string.Equals(rootVal, "Allow", StringComparison.OrdinalIgnoreCase) &&
                (npVal == null || string.Equals(npVal, "Allow", StringComparison.OrdinalIgnoreCase)))
                return MicPermission.Allowed;

            return MicPermission.Unknown;
        }
        catch
        {
            return MicPermission.Unknown;
        }
    }

    public static MicCheck ValidateCaptureReady(string? preferredName)
    {
        if (CheckWindowsPermission() == MicPermission.Denied)
            return new(false, NoDevice, null, "privacy",
                "Windows mikrofon ruxsati o‘chirilgan. Privacy → Microphone bo‘limidan yoqing.");

        int dev = ResolveDeviceNumber(preferredName, out var devName);
        if (dev == NoDevice)
            return new(false, NoDevice, null, "nodevice",
                "Mikrofon topilmadi. Qurilmani ulang yoki yozib buyruq bering.");

        return new(true, dev, devName, null, null);
    }

    public static void OpenWindowsMicSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:privacy-microphone") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Diagnostics.Note("mic.log", "open mic settings failed: " + ex.Message);
        }
    }
}
