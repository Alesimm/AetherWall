using AetherWall.Core;
using AetherWall.Engine.Interop;

namespace AetherWall.Engine;

/// <summary>
/// Finds the place in Explorer's window tree where a window ends up *behind the desktop icons*.
///
/// There is no documented API for this. Like every live-wallpaper app, we ask Progman (the desktop's
/// root window) to split the wallpaper layer from the icon layer by sending it message 0x052C, then we
/// put our own window in the gap. Two layouts exist:
///
///  * Raised desktop (Windows 11 24H2 and later): Progman keeps SHELLDLL_DefView (icons) and gets a
///    child WorkerW (static wallpaper). Our window becomes a child of Progman, directly below the icons.
///  * Legacy (up to 23H2): the icons move to a top-level WorkerW and an empty sibling WorkerW appears
///    behind them. Our window becomes a child of that empty WorkerW.  NOT TESTED YET on a real 23H2 machine.
///
/// The layout is detected from the window tree itself, never from the Windows build number.
/// </summary>
internal sealed class DesktopHost
{
    private const uint SpawnWorkerMessage = 0x052C;

    public nint Parent { get; private set; }

    /// <summary>Sibling our windows must sit directly below (the icon layer), or 0 when not needed.</summary>
    public nint InsertAfter { get; private set; }

    public bool IsRaisedDesktop { get; private set; }

    public bool Attach()
    {
        Parent = 0;
        InsertAfter = 0;

        var progman = Native.FindWindowW("Progman", null);
        if (progman == 0)
        {
            Log.Warn("Progman not found (is Explorer running?)");
            return false;
        }

        // Sent once per attach: Explorer reference-counts the split, repeating it is harmful.
        Native.SendMessageTimeoutW(progman, SpawnWorkerMessage, 0xD, 1, Native.SMTO_NORMAL, 1000, out _);

        var iconsInProgman = Native.FindWindowExW(progman, 0, "SHELLDLL_DefView", null);
        var workerInProgman = Native.FindWindowExW(progman, 0, "WorkerW", null);
        var progmanEx = (uint)Native.GetWindowLongPtr(progman, Native.GWL_EXSTYLE);

        if (iconsInProgman != 0 && (workerInProgman != 0 || (progmanEx & Native.WS_EX_NOREDIRECTIONBITMAP) != 0))
        {
            IsRaisedDesktop = true;
            Parent = progman;
            InsertAfter = iconsInProgman;
            Log.Info($"Desktop host: raised desktop (Progman=0x{progman:X}, icons=0x{iconsInProgman:X}, WorkerW=0x{workerInProgman:X})");
            return true;
        }

        // Legacy layout: the WorkerW that follows the one hosting the icons.
        nint legacyWorker = 0;
        Native.EnumWindowsProc callback = (top, _) =>
        {
            if (Native.FindWindowExW(top, 0, "SHELLDLL_DefView", null) != 0)
            {
                legacyWorker = Native.FindWindowExW(0, top, "WorkerW", null);
            }

            return true;
        };
        Native.EnumWindows(callback, 0);
        GC.KeepAlive(callback);

        if (legacyWorker != 0)
        {
            IsRaisedDesktop = false;
            Parent = legacyWorker;
            Log.Info($"Desktop host: legacy WorkerW=0x{legacyWorker:X}");
            return true;
        }

        Log.Warn("Desktop host: no known layout found");
        return false;
    }

    /// <summary>Turns <paramref name="hwnd"/> into a child of the desktop host covering <paramref name="screenBounds"/>, still invisible.</summary>
    public void Adopt(nint hwnd, RectI screenBounds)
    {
        var style = (uint)Native.GetWindowLongPtr(hwnd, Native.GWL_STYLE);
        style = (style & ~Native.WS_POPUP) | Native.WS_CHILD;
        Native.SetWindowLongPtr(hwnd, Native.GWL_STYLE, (nint)style);
        Native.SetParent(hwnd, Parent);
        // SetParent hace que DWM olvide la opacidad: hay que ponerla aquí, antes de mostrar la ventana,
        // o se vería negra hasta que empiece el fundido.
        Native.SetLayeredWindowAttributes(hwnd, 0, 0, Native.LWA_ALPHA);
        Place(hwnd, screenBounds);
    }

    public void Place(nint hwnd, RectI screenBounds)
    {
        var rect = new Native.RECT { Left = screenBounds.Left, Top = screenBounds.Top, Right = screenBounds.Right, Bottom = screenBounds.Bottom };
        Native.MapWindowPoints(0, Parent, ref rect, 2);
        Native.SetWindowPos(hwnd, InsertAfter, rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top,
            Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
    }
}
