using AetherWall.Engine.Interop;

namespace AetherWall.Engine;

internal static class WindowFinder
{
    /// <summary>
    /// Busca una ventana propia por su título, sea de primer nivel o hija del escritorio.
    /// FindWindow solo ve las primeras, y los fondos web pasan a ser hijos de Progman o WorkerW.
    /// </summary>
    public static nint FindByTitle(string title)
    {
        var found = Native.FindWindowW(null, title);
        if (found != 0)
        {
            return found;
        }

        Native.EnumWindowsProc callback = (top, _) =>
        {
            found = Native.FindWindowExW(top, 0, null, title);
            return found == 0;
        };
        Native.EnumWindows(callback, 0);
        GC.KeepAlive(callback);
        return found;
    }
}
