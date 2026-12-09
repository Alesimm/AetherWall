using System.Runtime.InteropServices;
using AetherWall.Core;
using AetherWall.Engine.Interop;

namespace AetherWall.Engine;

/// <param name="Id">
/// Identifies the physical monitor on its connector (its device interface path). Unlike
/// <paramref name="DeviceName"/> it does not move to another monitor when screens are reconnected or
/// reordered. Falls back to the device name when Windows cannot provide one (some remote sessions).
/// </param>
/// <param name="DeviceName">What Windows calls the output right now, e.g. \\.\DISPLAY1.</param>
/// <param name="Bounds">The whole monitor, in virtual-screen pixels.</param>
/// <param name="WorkArea">The monitor without the taskbar.</param>
public sealed record MonitorInfo(string Id, string DeviceName, RectI Bounds, RectI WorkArea, bool IsPrimary)
{
    /// <summary>"1" for \\.\DISPLAY1; falls back to the device name.</summary>
    public string ShortName => DeviceName.StartsWith(@"\\.\DISPLAY", StringComparison.OrdinalIgnoreCase)
        ? DeviceName[11..]
        : DeviceName;
}

public static class Monitors
{
    /// <summary>Monitors currently attached to the desktop, primary first, then left to right.</summary>
    public static unsafe IReadOnlyList<MonitorInfo> Enumerate()
    {
        var list = new List<MonitorInfo>();
        Native.MonitorEnumProc callback = (monitor, _, _, _) =>
        {
            var info = new Native.MONITORINFOEXW { cbSize = (uint)Marshal.SizeOf<Native.MONITORINFOEXW>() };
            if (Native.GetMonitorInfoW(monitor, ref info))
            {
                var (m, w) = (info.rcMonitor, info.rcWork);
                list.Add(new MonitorInfo(StableId(info.szDevice), info.szDevice,
                    new RectI(m.Left, m.Top, m.Right, m.Bottom), new RectI(w.Left, w.Top, w.Right, w.Bottom), (info.dwFlags & 1) != 0));
            }

            return true;
        };
        Native.EnumDisplayMonitors(0, 0, callback, 0);
        GC.KeepAlive(callback);
        return [.. list.OrderByDescending(m => m.IsPrimary).ThenBy(m => m.Bounds.Left).ThenBy(m => m.Bounds.Top)];
    }

    /// <summary>The device interface path of the monitor plugged into an output, or the output name itself.</summary>
    private static string StableId(string deviceName)
    {
        var device = new Native.DISPLAY_DEVICEW { cb = (uint)Marshal.SizeOf<Native.DISPLAY_DEVICEW>() };
        return Native.EnumDisplayDevicesW(deviceName, 0, ref device, Native.EDD_GET_DEVICE_INTERFACE_NAME)
            && !string.IsNullOrWhiteSpace(device.DeviceID)
            ? device.DeviceID
            : deviceName;
    }
}
