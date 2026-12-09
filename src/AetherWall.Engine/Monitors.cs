using AetherWall.Core;
using AetherWall.Engine.Interop;

namespace AetherWall.Engine;

public sealed record MonitorInfo(string DeviceName, RectI Bounds, bool IsPrimary)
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
            var info = new Native.MONITORINFOEXW { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.MONITORINFOEXW>() };
            if (Native.GetMonitorInfoW(monitor, ref info))
            {
                var r = info.rcMonitor;
                list.Add(new MonitorInfo(info.szDevice, new RectI(r.Left, r.Top, r.Right, r.Bottom), (info.dwFlags & 1) != 0));
            }

            return true;
        };
        Native.EnumDisplayMonitors(0, 0, callback, 0);
        GC.KeepAlive(callback);
        return [.. list.OrderByDescending(m => m.IsPrimary).ThenBy(m => m.Bounds.Left).ThenBy(m => m.Bounds.Top)];
    }
}
