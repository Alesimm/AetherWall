using AetherWall.Core;
using AetherWall.Engine.Interop;
using Windows.UI.Composition;

namespace AetherWall.Engine;

/// <summary>What a wallpaper window needs to know about the wallpaper it shows.</summary>
internal sealed record WallpaperRequest(MonitorInfo Monitor, string Path, WallpaperKind Kind, FitMode Fit, long GifCacheBudgetBytes, bool WebApproved = false, int ShaderTargetFps = 60, string? ContentHash = null);

/// <summary>One borderless window per monitor, living behind the desktop icons.</summary>
internal sealed class WallpaperWindow : IDisposable
{
    private readonly IWallpaperRenderer _renderer;
    private readonly Action _problemChanged;
    private readonly DeepSuspendTracker _power = new();

    /// <param name="problemChanged">Called on the engine thread whenever <see cref="Problem"/> changes.</param>
    public WallpaperWindow(DesktopHost host, WallpaperRequest request, Compositor compositor, ImageSurfaceFactory surfaces, bool muted,
        int volume, Action problemChanged)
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

        try
        {
            _renderer = request.Kind switch
            {
                WallpaperKind.Video => new VideoRenderer(Hwnd, compositor, surfaces, request.Path, b.Width, b.Height, muted, volume, request.Fit, ReportProblem),
                WallpaperKind.Web => new WebRenderer(Hwnd, request, muted, ReportProblem),
                WallpaperKind.Shader => new ShaderRenderer(Hwnd, request.Path, b, request.ShaderTargetFps, ReportProblem),
                _ => new ImageRenderer(Hwnd, compositor, surfaces, request.Path, b.Width, b.Height, request.Fit, ReportProblem,
                    request.GifCacheBudgetBytes),
            };

            host.Adopt(Hwnd, b);
        }
        catch
        {
            // Nadie llamará a Dispose: sin esto quedaría una ventana huérfana por cada intento.
            _renderer?.Dispose();
            WindowClass.Destroy(Hwnd);
            throw;
        }
    }

    public nint Hwnd { get; }

    public WallpaperRequest Request { get; private set; }

    public void UpdateMonitor(MonitorInfo monitor) => Request = Request with { Monitor = monitor };

    /// <summary>Why this wallpaper is not showing, in words for the user; null when all is well.</summary>
    public string? Problem { get; private set; }

    public bool IsAlive => Native.IsWindow(Hwnd);

    /// <summary>Stills never change, so there is nothing to pause and no reason to watch other windows for them.</summary>
    public bool IsAnimated => _renderer.IsAnimated;

    public MonitorPowerState PowerState => _power.State;

    /// <summary>
    /// Advances the power state (Running / Paused / DeepSuspended). Returns true when transitioning into DeepSuspended.
    /// </summary>
    public bool UpdatePowerState(bool shouldPause, TimeSpan now, TimeSpan deepSuspendAfter, TimeSpan pauseDelay = default)
    {
        var previous = _power.State;
        var next = _power.Update(shouldPause, now, deepSuspendAfter, pauseDelay);
        if (next == previous)
        {
            return false;
        }

        switch (next)
        {
            case MonitorPowerState.Running:
                Log.Info($"Display {Request.Monitor.ShortName}: resumed");
                _renderer.SetDeepSuspended(false);
                _renderer.SetPaused(false);
                return false;

            case MonitorPowerState.Paused:
                Log.Info($"Display {Request.Monitor.ShortName}: paused");
                _renderer.SetDeepSuspended(false);
                _renderer.SetPaused(true);
                return false;

            case MonitorPowerState.DeepSuspended:
                Log.Info($"Display {Request.Monitor.ShortName}: deep-suspended");
                _renderer.SetPaused(true);
                _renderer.SetDeepSuspended(true);
                return true;

            default:
                return false;
        }
    }

    public void SetMuted(bool muted) => _renderer.SetMuted(muted);

    public void SetVolume(int volume) => _renderer.SetVolume(volume);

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
        _renderer?.HandleMessage(hwnd, message, wParam, lParam);
}
