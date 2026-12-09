using AetherWall.Core;
using AetherWall.Engine.Interop;
using Windows.UI.Composition;

namespace AetherWall.Engine;

/// <summary>One borderless window per monitor, living behind the desktop icons.</summary>
internal sealed class WallpaperWindow : IDisposable
{
    private readonly IWallpaperRenderer _renderer;
    private bool _paused;

    public WallpaperWindow(DesktopHost host, MonitorInfo monitor, string path, WallpaperKind kind, Compositor compositor, ImageSurfaceFactory surfaces, bool muted)
    {
        Monitor = monitor;
        Path = path;
        var b = monitor.Bounds;

        // Layered (alpha 255) *before* SetParent: on the raised desktop, Progman has no surface of its
        // own, so only layered children are composed by DWM.
        Hwnd = WindowClass.Create("AetherWall Wallpaper",
            Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_LAYERED, Native.WS_POPUP,
            b.Left, b.Top, b.Width, b.Height, OnMessage);
        Native.SetLayeredWindowAttributes(Hwnd, 0, 255, Native.LWA_ALPHA);

        _renderer = kind == WallpaperKind.Video
            ? new VideoRenderer(Hwnd, compositor, path, b.Width, b.Height, muted)
            : new ImageRenderer(Hwnd, compositor, surfaces, path, b.Width, b.Height);

        host.Adopt(Hwnd, b);
    }

    public nint Hwnd { get; }

    public MonitorInfo Monitor { get; }

    public string Path { get; }

    public bool IsAlive => Native.IsWindow(Hwnd);

    public void SetPaused(bool paused)
    {
        if (_paused != paused)
        {
            _paused = paused;
            Log.Info($"{Monitor.DeviceName}: {(paused ? "paused" : "resumed")}");
            _renderer.SetPaused(paused);
        }
    }

    public void SetMuted(bool muted) => _renderer.SetMuted(muted);

    public void Dispose()
    {
        _renderer.Dispose();
        WindowClass.Destroy(Hwnd);
    }

    private nint? OnMessage(nint hwnd, uint message, nuint wParam, nint lParam) =>
        _renderer.HandleMessage(hwnd, message, wParam, lParam);
}
