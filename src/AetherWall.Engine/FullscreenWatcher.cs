using AetherWall.Core;
using AetherWall.Engine.Interop;

namespace AetherWall.Engine;

/// <summary>
/// Knows which monitors are completely hidden by a fullscreen window (a game, a video, a presentation).
///
/// It only *looks at window geometry from the outside*: which window is in the foreground, where it is,
/// whether it is still visible. It never opens, reads or hooks the other process, so it is invisible to
/// anti-cheat systems. A monitor stays "covered" for as long as that same window keeps covering it, even
/// if the user clicks on another monitor.
/// </summary>
internal sealed class FullscreenWatcher
{
    private static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", WindowClass.Name,
    };

    private readonly Dictionary<string, nint> _coveredBy = new(StringComparer.OrdinalIgnoreCase);

    public bool IsCovered(string monitorDevice) => _coveredBy.ContainsKey(monitorDevice);

    /// <summary>Re-evaluates the state. Returns true when something changed.</summary>
    public bool Poll(IReadOnlyList<MonitorInfo> monitors)
    {
        var changed = false;

        foreach (var (device, hwnd) in _coveredBy.ToArray())
        {
            var monitor = monitors.FirstOrDefault(m => string.Equals(m.DeviceName, device, StringComparison.OrdinalIgnoreCase));
            if (monitor is null || !StillCovers(hwnd, monitor.Bounds))
            {
                _coveredBy.Remove(device);
                changed = true;
            }
        }

        var foreground = Native.GetForegroundWindow();
        if (foreground != 0 && IsCandidate(foreground) && Native.GetWindowRect(foreground, out var r))
        {
            var window = new RectI(r.Left, r.Top, r.Right, r.Bottom);
            foreach (var monitor in monitors)
            {
                if (PausePolicy.CoversMonitor(window, monitor.Bounds)
                    && (!_coveredBy.TryGetValue(monitor.DeviceName, out var current) || current != foreground))
                {
                    _coveredBy[monitor.DeviceName] = foreground;
                    changed = true;
                }
            }
        }

        return changed;
    }

    private static bool StillCovers(nint hwnd, RectI monitor) =>
        IsCandidate(hwnd)
        && Native.GetWindowRect(hwnd, out var r)
        && PausePolicy.CoversMonitor(new RectI(r.Left, r.Top, r.Right, r.Bottom), monitor);

    private static bool IsCandidate(nint hwnd)
    {
        if (!Native.IsWindow(hwnd) || !Native.IsWindowVisible(hwnd) || Native.IsIconic(hwnd))
        {
            return false;
        }

        // Cloaked = exists but is not shown (other virtual desktop, suspended store app).
        if (Native.DwmGetWindowAttribute(hwnd, Native.DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 && cloaked != 0)
        {
            return false;
        }

        return !ShellClasses.Contains(Native.GetClassName(hwnd));
    }
}
