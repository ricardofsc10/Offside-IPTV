namespace Offside.App.Win32;

public enum GpuVendor { Unknown, Nvidia, Amd, Intel }

/// <summary>A placa gráfica do ecrã principal, para escolher o perfil do mpv.</summary>
public static class GpuInfo
{
    public static (GpuVendor Vendor, string Name) Detect()
    {
        var device = new Native.DISPLAY_DEVICE { cb = System.Runtime.InteropServices.Marshal.SizeOf<Native.DISPLAY_DEVICE>() };
        string? first = null;
        for (var i = 0; Native.EnumDisplayDevices(null, i, ref device, 0); i++)
        {
            var name = device.DeviceString ?? "";
            if ((device.StateFlags & Native.DISPLAY_DEVICE_PRIMARY_DEVICE) != 0) return (VendorOf(name), name);
            if ((device.StateFlags & Native.DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) != 0) first ??= name;
            device = new Native.DISPLAY_DEVICE { cb = device.cb };
        }
        return first == null ? (GpuVendor.Unknown, "") : (VendorOf(first), first);
    }

    internal static GpuVendor VendorOf(string name)
    {
        var lower = name.ToLowerInvariant();
        if (lower.Contains("nvidia") || lower.Contains("geforce") || lower.Contains("quadro")) return GpuVendor.Nvidia;
        if (lower.Contains("amd") || lower.Contains("radeon")) return GpuVendor.Amd;
        if (lower.Contains("intel")) return GpuVendor.Intel;
        return GpuVendor.Unknown;
    }
}
