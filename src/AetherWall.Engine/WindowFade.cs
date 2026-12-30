using System.Diagnostics;
using AetherWall.Engine.Interop;

namespace AetherWall.Engine;

/// <summary>
/// Hace aparecer poco a poco una ventana con <c>WS_EX_LAYERED</c>. Va en su propio hilo, al ritmo del
/// compositor de Windows, para que cargar un fondo en el hilo del motor no provoque tirones.
/// </summary>
internal sealed class WindowFade : IDisposable
{
    private readonly Thread _thread;
    private volatile bool _cancelled;

    /// <param name="doneMessage">Se envía a la ventana cuando ya es totalmente opaca.</param>
    public WindowFade(nint hwnd, TimeSpan duration, uint doneMessage)
    {
        _thread = new Thread(() => Run(hwnd, duration, doneMessage)) { IsBackground = true, Name = "AetherWall-Fade" };
        _thread.Start();
    }

    /// <summary>Opacidad en un momento de la transición (0 a 1): empieza y termina con suavidad.</summary>
    internal static byte AlphaAt(double progress)
    {
        var t = Math.Clamp(progress, 0, 1);
        return (byte)Math.Round(255 * t * t * t * (t * ((t * 6) - 15) + 10));
    }

    public void Dispose()
    {
        _cancelled = true;
        _thread.Join(200);
    }

    private void Run(nint hwnd, TimeSpan duration, uint doneMessage)
    {
        var clock = Stopwatch.StartNew();
        var last = -1;
        while (!_cancelled)
        {
            var alpha = duration > TimeSpan.Zero ? AlphaAt(clock.Elapsed / duration) : byte.MaxValue;
            if (alpha != last)
            {
                Native.SetLayeredWindowAttributes(hwnd, 0, alpha, Native.LWA_ALPHA);
                last = alpha;
            }

            if (alpha == byte.MaxValue)
            {
                Native.DwmFlush(); // la capa opaca ya está en pantalla cuando se quite lo de debajo
                Native.PostMessageW(hwnd, doneMessage, 0, 0);
                return;
            }

            if (Native.DwmFlush() != 0)
            {
                Thread.Sleep(8);
            }
        }
    }
}
