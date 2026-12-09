using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AetherWall.Engine.Interop;

namespace AetherWall.Engine;

/// <summary>Return null to fall through to DefWindowProc.</summary>
internal delegate nint? MessageHandler(nint hwnd, uint message, nuint wParam, nint lParam);

/// <summary>One window class and one native WndProc for the whole engine; messages are routed per HWND.</summary>
internal static unsafe class WindowClass
{
    public const string Name = "AetherWall.Window";
    private static readonly Dictionary<nint, MessageHandler> Handlers = [];
    private static bool _registered;

    public static nint Create(string title, uint exStyle, uint style, int x, int y, int width, int height, MessageHandler handler)
    {
        EnsureRegistered();
        var hwnd = Native.CreateWindowExW(exStyle, Name, title, style, x, y, width, height, 0, 0, Native.GetModuleHandleW(null), 0);
        if (hwnd == 0)
        {
            throw new InvalidOperationException($"CreateWindowEx failed (error {Marshal.GetLastPInvokeError()}).");
        }

        Handlers[hwnd] = handler;
        return hwnd;
    }

    public static void Destroy(nint hwnd)
    {
        Handlers.Remove(hwnd);
        if (hwnd != 0 && Native.IsWindow(hwnd))
        {
            Native.DestroyWindow(hwnd);
        }
    }

    private static void EnsureRegistered()
    {
        if (_registered)
        {
            return;
        }

        fixed (char* name = Name)
        {
            var wc = new Native.WNDCLASSEXW
            {
                cbSize = (uint)sizeof(Native.WNDCLASSEXW),
                lpfnWndProc = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint>)&WndProc,
                hInstance = Native.GetModuleHandleW(null),
                lpszClassName = name,
            };
            if (Native.RegisterClassExW(wc) == 0)
            {
                throw new InvalidOperationException($"RegisterClassEx failed (error {Marshal.GetLastPInvokeError()}).");
            }
        }

        _registered = true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WndProc(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        try
        {
            if (Handlers.TryGetValue(hwnd, out var handler) && handler(hwnd, message, wParam, lParam) is { } result)
            {
                return result;
            }
        }
        catch (Exception ex)
        {
            // An exception must never cross the native boundary.
            Log.Error($"Unhandled exception in message 0x{message:X}", ex);
        }

        return Native.DefWindowProcW(hwnd, message, wParam, lParam);
    }
}
