using AetherWall.Core;
using AetherWall.Engine.Interop;

namespace AetherWall.Engine;

/// <summary>
/// Lists the windows that can hide the desktop, so the engine knows when nobody can see a wallpaper
/// (a game, a maximized browser, two windows side by side).
///
/// It only *looks at windows from the outside*: whether they are visible, where they are and which
/// styles they declare. It never opens, reads or hooks the other process, so it is invisible to
/// anti-cheat systems. What to make of the list is decided in <see cref="PausePolicy"/>.
/// </summary>
internal static class WindowWatcher
{
    private static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", WindowClass.Name,
    };

    /// <summary>Visible bounds of every top-level window that really covers what is behind it.</summary>
    public static List<RectI> OpaqueWindows()
    {
        var result = new List<RectI>();
        var foreground = Native.GetForegroundWindow();
        Native.EnumWindowsProc callback = (hwnd, _) =>
        {
            if (IsOpaque(hwnd, hwnd == foreground) && TryGetVisibleBounds(hwnd, out var bounds) && !bounds.IsEmpty)
            {
                result.Add(bounds);
            }

            return true;
        };
        Native.EnumWindows(callback, 0);
        GC.KeepAlive(callback);
        return result;
    }

    private static bool IsOpaque(nint hwnd, bool isForeground)
    {
        if (!Native.IsWindowVisible(hwnd) || Native.IsIconic(hwnd))
        {
            return false;
        }

        // Cloaked = exists but is not shown (other virtual desktop, suspended store app).
        if (Native.DwmGetWindowAttribute(hwnd, Native.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
        {
            return false;
        }

        var exStyle = (uint)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE);

        // Click-through windows are overlays by definition (performance counters, screen dimmers, rulers).
        if ((exStyle & Native.WS_EX_TRANSPARENT) != 0)
        {
            return false;
        }

        // Windows that never take focus are overlays too (GPU overlays sit fullscreen and invisible all day),
        // unless the user is working in one right now.
        if ((exStyle & Native.WS_EX_NOACTIVATE) != 0 && !isForeground)
        {
            return false;
        }

        // Layered windows are see-through unless they say otherwise. Per-pixel alpha (the call fails) cannot be known.
        if ((exStyle & Native.WS_EX_LAYERED) != 0)
        {
            if (!Native.GetLayeredWindowAttributes(hwnd, out _, out var alpha, out var flags)
                || (flags & Native.LWA_COLORKEY) != 0
                || ((flags & Native.LWA_ALPHA) != 0 && alpha < 255))
            {
                return false;
            }
        }

        return !ShellClasses.Contains(Native.GetClassName(hwnd));
    }

    /// <summary>The part of the window the user sees: GetWindowRect also counts the invisible resize border.</summary>
    private static bool TryGetVisibleBounds(nint hwnd, out RectI bounds)
    {
        if (Native.DwmGetWindowAttribute(hwnd, Native.DWMWA_EXTENDED_FRAME_BOUNDS, out Native.RECT frame, 16) == 0
            || Native.GetWindowRect(hwnd, out frame))
        {
            bounds = new RectI(frame.Left, frame.Top, frame.Right, frame.Bottom);
            return true;
        }

        bounds = default;
        return false;
    }
}
