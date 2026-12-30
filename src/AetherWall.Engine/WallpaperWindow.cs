using System.Diagnostics;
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

    private const nuint RevealTimer = 120;
    private const uint RevealedMessage = Native.WM_APP + 40;
    private const uint RevealPollMs = 30, SlowRevealPollMs = 500;
    private static readonly TimeSpan PictureTimeout = TimeSpan.FromSeconds(10);
    private readonly TimeSpan _transition;
    private readonly long _createdAt = Stopwatch.GetTimestamp();
    private WallpaperWindow? _previous; // sigue a la vista debajo hasta que esta la tape del todo
    private WindowFade? _fade;

    /// <summary>
    /// La ventana nace invisible y aparece con un fundido cuando su fondo ya tiene imagen.
    /// </summary>
    /// <param name="problemChanged">Called on the engine thread whenever <see cref="Problem"/> changes.</param>
    /// <param name="previous">El fondo que sustituye. Si el constructor termina bien, esta ventana se encarga de cerrarlo.</param>
    public WallpaperWindow(DesktopHost host, WallpaperRequest request, Compositor compositor, ImageSurfaceFactory surfaces, bool muted,
        int volume, Action problemChanged, TimeSpan transition = default, WallpaperWindow? previous = null)
    {
        Request = request;
        _transition = transition;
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
                WallpaperKind.Web => new WebRenderer(Hwnd, request, muted, ReportProblem, transition),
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

        _previous = previous?.TakeVisible();
        Native.SetTimer(Hwnd, RevealTimer, RevealPollMs, 0);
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

    /// <summary>Lo que se ve ahora mismo: esta ventana o, si todavía no había aparecido, la que tiene debajo.</summary>
    private WallpaperWindow? TakeVisible()
    {
        if (_fade is not null)
        {
            return this;
        }

        var below = _previous;
        _previous = null;
        Dispose();
        return below;
    }

    /// <summary>Espera a que haya imagen de verdad antes de tapar el fondo anterior: así nunca se ve negro.</summary>
    private void TryReveal()
    {
        if (_renderer.HasPicture)
        {
            Native.KillTimer(Hwnd, RevealTimer);
            _previous?.SetMuted(true);
            // Con el escritorio tapado o bloqueado nadie vería el fundido.
            _fade = new WindowFade(Hwnd, _power.State == MonitorPowerState.Running ? _transition : TimeSpan.Zero, RevealedMessage);
        }
        else if (Problem is not null || Stopwatch.GetElapsedTime(_createdAt) > PictureTimeout)
        {
            // No se puede mostrar: queda a la vista el fondo de Windows. Si se recupera, aparecerá.
            ReleasePrevious();
            Native.SetTimer(Hwnd, RevealTimer, SlowRevealPollMs, 0);
        }
    }

    private void ReleasePrevious()
    {
        _previous?.Dispose();
        _previous = null;
    }

    public void Dispose()
    {
        Native.KillTimer(Hwnd, RevealTimer);
        _fade?.Dispose();
        ReleasePrevious();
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

    private nint? OnMessage(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        if (message == Native.WM_TIMER && wParam == RevealTimer)
        {
            TryReveal();
            return 0;
        }

        if (message == RevealedMessage)
        {
            ReleasePrevious();
            return 0;
        }

        return _renderer?.HandleMessage(hwnd, message, wParam, lParam);
    }
}
