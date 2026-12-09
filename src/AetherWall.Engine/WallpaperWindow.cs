using AetherWall.Core;
using AetherWall.Engine.Interop;
using Windows.UI.Composition;

namespace AetherWall.Engine;

/// <summary>What a wallpaper window needs to know about the wallpaper it shows.</summary>
internal sealed record WallpaperRequest(MonitorInfo Monitor, string Path, WallpaperKind Kind, FitMode Fit);

/// <summary>One borderless window per monitor, living behind the desktop icons.</summary>
internal sealed class WallpaperWindow : IDisposable
{
    private readonly IWallpaperRenderer _renderer;
    private readonly Action _problemChanged;
    private bool _paused;

    /// <param name="problemChanged">Called on the engine thread whenever <see cref="Problem"/> changes.</param>
    public WallpaperWindow(DesktopHost host, WallpaperRequest request, Compositor compositor, ImageSurfaceFactory surfaces, bool muted,
        Action problemChanged)
    {
        Request = request;
        _problemChanged = problemChanged;
        var b = request.Monitor.Bounds;

        // Layered (alpha 255) *before* SetParent: on the raised desktop, Progman has no surface of its
        // own, so only layered children are composed by DWM.
        Hwnd = WindowClass.Create("AetherWall Wallpaper",
            Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_LAYERED, Native.WS_POPUP,
            b.Left, b.Top, b.Width, b.Height, OnMessage);
        Native.SetLayeredWindowAttributes(Hwnd, 0, 255, Native.LWA_ALPHA);

        _renderer = request.Kind == WallpaperKind.Video
            ? new VideoRenderer(Hwnd, compositor, request.Path, b.Width, b.Height, muted, request.Fit, ReportProblem)
            : new ImageRenderer(Hwnd, compositor, surfaces, request.Path, b.Width, b.Height, request.Fit, ReportProblem);

        host.Adopt(Hwnd, b);
    }

    public nint Hwnd { get; }

    public WallpaperRequest Request { get; }

    /// <summary>Why this wallpaper is not showing, in words for the user; null when all is well.</summary>
    public string? Problem { get; private set; }

    public bool IsAlive => Native.IsWindow(Hwnd);

    /// <summary>Stills never change, so there is nothing to pause and no reason to watch other windows for them.</summary>
    public bool IsAnimated => _renderer.IsAnimated;

    public void SetPaused(bool paused)
    {
        if (_paused != paused)
        {
            _paused = paused;
            Log.Info($"Display {Request.Monitor.ShortName}: {(paused ? "paused" : "resumed")}");
            _renderer.SetPaused(paused);
        }
    }

    public void SetMuted(bool muted) => _renderer.SetMuted(muted);

    public void Dispose()
    {
        _renderer.Dispose();
        WindowClass.Destroy(Hwnd);
    }

    private void ReportProblem(string? problem)
    {
        if (!string.Equals(Problem, problem, StringComparison.Ordinal))
        {
            Problem = problem;
            _problemChanged();
        }
    }

    private nint? OnMessage(nint hwnd, uint message, nuint wParam, nint lParam) =>
        _renderer.HandleMessage(hwnd, message, wParam, lParam);
}
