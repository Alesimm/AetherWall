using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using AetherWall.Core;
using AetherWall.Engine.Interop;
using Windows.Graphics.Imaging;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;

namespace AetherWall.Engine;

internal interface IWallpaperRenderer : IDisposable
{
    /// <summary>True when the wallpaper moves, so pausing it while hidden saves work.</summary>
    bool IsAnimated { get; }

    void SetPaused(bool paused);

    void SetMuted(bool muted);

    nint? HandleMessage(nint hwnd, uint message, nuint wParam, nint lParam);
}

/// <summary>
/// What every renderer puts in its window: a black background and, on top, one visual with the
/// wallpaper. Black shows through wherever the wallpaper is transparent or does not reach.
/// </summary>
internal sealed class WallpaperVisuals : IDisposable
{
    private readonly DesktopWindowTarget _target;
    private readonly SpriteVisual _root;

    public WallpaperVisuals(nint hwnd, Compositor compositor)
    {
        _root = compositor.CreateSpriteVisual();
        _root.RelativeSizeAdjustment = Vector2.One;
        _root.Brush = compositor.CreateColorBrush(Windows.UI.Color.FromArgb(255, 0, 0, 0));

        Content = compositor.CreateSpriteVisual();
        Content.RelativeSizeAdjustment = Vector2.One;
        _root.Children.InsertAtTop(Content);

        _target = CompositionInterop.CreateWindowTarget(compositor, hwnd);
        _target.Root = _root;
    }

    public SpriteVisual Content { get; }

    /// <summary>Makes a brush place its surface the way the user asked, centred.</summary>
    public static void ApplyFit(CompositionSurfaceBrush brush, FitMode fit)
    {
        brush.Stretch = fit switch
        {
            FitMode.Fit => CompositionStretch.Uniform,
            FitMode.Stretch => CompositionStretch.Fill,
            FitMode.Center => CompositionStretch.None,
            _ => CompositionStretch.UniformToFill,
        };
        brush.HorizontalAlignmentRatio = 0.5f;
        brush.VerticalAlignmentRatio = 0.5f;
    }

    public void Dispose()
    {
        _target.Root = null;
        _target.Dispose();
        Content.Dispose();
        _root.Dispose();
    }
}

/// <summary>
/// Images. A still is decoded once, scaled to the monitor, uploaded to a GPU surface and handed to the
/// Windows compositor; after that our process does no work at all for it.
///
/// An animated GIF is decoded frame by frame, at the right speed, the first time it plays. Each finished
/// frame is kept as its own GPU surface; once the last one is there the decoder is closed and a timer just
/// switches surfaces, which costs next to nothing. GIFs too long or too large for that budget keep being
/// decoded as they play (several percent of a CPU core: decoding GIF is slow).
///
/// Why not ordinary GDI painting: on the raised desktop (Windows 11 24H2+) only composition content
/// of a window placed under Progman is shown; WM_PAINT and UpdateLayeredWindow output is not.
/// Verified on 26H2 (build 26300).
/// </summary>
internal sealed class ImageRenderer : IWallpaperRenderer
{
    public const uint FrameReadyMessage = Native.WM_APP + 20;

    /// <summary>GPU memory one animation may use for its frames before it falls back to decoding as it plays.</summary>
    public const long FrameCacheBudgetBytes = 384L * 1024 * 1024;

    private const nuint FrameTimer = 78;
    private readonly string _name;
    private readonly nint _hwnd;
    private readonly int _width;
    private readonly int _height;
    private readonly FitMode _fit;
    private readonly Compositor _compositor;
    private readonly ImageSurfaceFactory _surfaces;
    private readonly WallpaperVisuals _visuals;
    private readonly Action<string?> _reportProblem;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _pendingLock = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    // Handed from the loading task to the engine thread, under _pendingLock.
    private PendingFrame? _pending;
    private string? _failure;

    // Engine thread only.
    private CompositionDrawingSurface? _surface;   // the still, or the one surface reused while decoding as it plays
    private CompositionSurfaceBrush? _brush;
    private List<CachedFrame>? _cache = [];         // null once the animation turned out not to fit the budget
    private long _cacheBytes;
    private bool _cachePlaying;                     // every frame is on the GPU: no decoder, just the timer
    private int _cacheIndex;
    private TimeSpan _due;
    private bool _paused;

    private volatile bool _animated;
    private volatile TaskCompletionSource _resume = Completed();

    public ImageRenderer(nint hwnd, Compositor compositor, ImageSurfaceFactory surfaces, string path, int width, int height,
        FitMode fit, Action<string?> reportProblem)
    {
        _name = Path.GetFileName(path);
        _hwnd = hwnd;
        _width = width;
        _height = height;
        _fit = fit;
        _compositor = compositor;
        _surfaces = surfaces;
        _reportProblem = reportProblem;
        _visuals = new WallpaperVisuals(hwnd, compositor);

        _ = Task.Run(() => LoadAsync(path, _stop.Token));
    }

    public bool IsAnimated => _animated;

    public void SetPaused(bool paused)
    {
        if (_paused == paused)
        {
            return;
        }

        _paused = paused;
        if (paused)
        {
            _resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Native.KillTimer(_hwnd, FrameTimer);
        }
        else
        {
            _resume.TrySetResult();
            if (_cachePlaying)
            {
                _due = _clock.Elapsed;
                ScheduleNextFrame(_cache![_cacheIndex].Delay);
            }
        }
    }

    public void SetMuted(bool muted)
    {
    }

    public nint? HandleMessage(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        switch (message)
        {
            case FrameReadyMessage:
                Present();
                return 0;
            case Native.WM_TIMER when wParam == FrameTimer:
                Native.KillTimer(hwnd, FrameTimer);
                ShowNextCachedFrame();
                return 0;
            case Native.WM_ERASEBKGND:
                return 1;
            default:
                return null;
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _resume.TrySetResult();
        Native.KillTimer(_hwnd, FrameTimer);
        lock (_pendingLock)
        {
            _pending?.Presented.TrySetResult(false);
            _pending = null;
        }

        try
        {
            _visuals.Dispose();
            DisposeCache();
            _brush?.Dispose();
            _surface?.Dispose();
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException or InvalidOperationException)
        {
            Log.Warn($"Image cleanup '{_name}': {ex.Message}");
        }
    }

    private static TaskCompletionSource Completed()
    {
        var source = new TaskCompletionSource();
        source.SetResult();
        return source;
    }

    // ---- loading task ---------------------------------------------------------------------

    private async Task LoadAsync(string path, CancellationToken stop)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var stream = file.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(stream);

            if (MediaFormats.MayBeAnimated(path) && await AnimatedImage.TryCreateAsync(decoder).ConfigureAwait(false) is { } animation)
            {
                Log.Info($"Animated image: {_name} {animation.Width}x{animation.Height}, {animation.FrameCount} frames -> {_width}x{_height} ({_fit})");
                _animated = true;
                await PlayAsync(animation, stop).ConfigureAwait(false);
                return;
            }

            var pixels = await StillImage.RenderAsync(decoder, _width, _height, _fit).ConfigureAwait(false);
            Log.Info($"Image ready: {_name} {decoder.OrientedPixelWidth}x{decoder.OrientedPixelHeight} -> {_width}x{_height} ({_fit})");
            await PublishAsync(new PendingFrame(pixels, _width, _height, 0, 1, TimeSpan.Zero)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The wallpaper was replaced while loading.
        }
        catch (Exception ex)
        {
            Log.Error($"Cannot decode image '{_name}'", ex);
            lock (_pendingLock)
            {
                _failure = $"No se puede abrir «{_name}». El archivo está dañado o Windows no tiene el códec de ese formato.";
            }

            Native.PostMessageW(_hwnd, FrameReadyMessage, 0, 0);
        }
    }

    /// <summary>Decodes frames just before they are due, until the engine thread says it has them all.</summary>
    private async Task PlayAsync(AnimatedImage animation, CancellationToken stop)
    {
        var due = TimeSpan.Zero;
        while (!stop.IsCancellationRequested)
        {
            await _resume.Task.ConfigureAwait(false); // paused: nothing is decoded, nothing is uploaded
            stop.ThrowIfCancellationRequested();

            var index = animation.NextIndex;
            var delay = await animation.RenderNextAsync().ConfigureAwait(false);

            var wait = due - _clock.Elapsed;
            if (wait > TimeSpan.FromMilliseconds(1))
            {
                await Task.Delay(wait, stop).ConfigureAwait(false);
            }
            else if (wait < TimeSpan.FromMilliseconds(-250))
            {
                due = _clock.Elapsed; // after a pause, or decoding cannot keep up: do not try to catch up
            }

            // The canvas is reused for the next frame, so wait until this one has been copied to the GPU.
            var frame = new PendingFrame(animation.Canvas, animation.Width, animation.Height, index, animation.FrameCount, delay);
            if (!await PublishAsync(frame).ConfigureAwait(false))
            {
                return; // every frame is cached on the GPU: the file is closed on the way out
            }

            due += delay;
        }
    }

    /// <summary>Hands a frame to the engine thread. Completes with false when no more frames are wanted.</summary>
    private Task<bool> PublishAsync(PendingFrame frame)
    {
        lock (_pendingLock)
        {
            if (_stop.IsCancellationRequested)
            {
                return Task.FromResult(false);
            }

            _pending = frame;
        }

        Native.PostMessageW(_hwnd, FrameReadyMessage, 0, 0);
        return frame.Presented.Task;
    }

    // ---- engine thread --------------------------------------------------------------------

    private void Present()
    {
        PendingFrame? frame;
        lock (_pendingLock)
        {
            if (_failure is { } failure)
            {
                _failure = null;
                _reportProblem(failure);
                return;
            }

            (frame, _pending) = (_pending, null);
        }

        if (frame is null)
        {
            return;
        }

        var wantMore = true;
        try
        {
            wantMore = _animated ? PresentAnimationFrame(frame) : PresentStill(frame);
        }
        catch (Exception ex)
        {
            Log.Error($"Cannot present image '{_name}'", ex);
        }
        finally
        {
            frame.Presented.TrySetResult(wantMore);
        }
    }

    private bool PresentStill(PendingFrame frame)
    {
        _surface = _surfaces.CreateSurface(frame.Pixels, frame.Width, frame.Height);
        _brush = _compositor.CreateSurfaceBrush(_surface);
        _brush.Stretch = CompositionStretch.Fill; // already exactly the monitor's pixels
        _visuals.Content.Brush = _brush;
        return false;
    }

    /// <summary>Returns false once the whole animation is cached and the decoder can stop.</summary>
    private bool PresentAnimationFrame(PendingFrame frame)
    {
        var bytes = (long)frame.Width * frame.Height * 4;
        if (_cache is not null && _cacheBytes + bytes > FrameCacheBudgetBytes)
        {
            Log.Info($"Animated image '{_name}' does not fit in the frame cache ({frame.Count} frames of {bytes / 1048576.0:F1} MB); decoding as it plays");
            DisposeCache();
        }

        if (_cache is null)
        {
            _surface ??= _surfaces.CreateSurface(frame.Width, frame.Height);
            _surfaces.Upload(_surface, frame.Pixels, frame.Width, frame.Height);
            Show(_surface);
            return true;
        }

        var surface = _surfaces.CreateSurface(frame.Pixels, frame.Width, frame.Height);
        _cache.Add(new CachedFrame(surface, frame.Delay));
        _cacheBytes += bytes;
        Show(surface);
        if (frame.Index < frame.Count - 1)
        {
            return true;
        }

        Log.Info($"Animated image '{_name}': {_cache.Count} frames cached on the GPU ({_cacheBytes / 1048576.0:F0} MB); decoder closed");
        _cachePlaying = true;
        _cacheIndex = _cache.Count - 1;
        _due = _clock.Elapsed;
        if (!_paused)
        {
            ScheduleNextFrame(frame.Delay);
        }

        return false;
    }

    private void ShowNextCachedFrame()
    {
        if (!_cachePlaying || _paused || _cache is null || _stop.IsCancellationRequested)
        {
            return;
        }

        _cacheIndex = (_cacheIndex + 1) % _cache.Count;
        Show(_cache[_cacheIndex].Surface);
        ScheduleNextFrame(_cache[_cacheIndex].Delay);
    }

    /// <summary>Arms the timer for the frame after the current one, correcting the timer's own lateness.</summary>
    private void ScheduleNextFrame(TimeSpan delay)
    {
        _due += delay;
        var wait = (_due - _clock.Elapsed).TotalMilliseconds;
        if (wait < -250)
        {
            _due = _clock.Elapsed;
            wait = 0;
        }

        Native.SetTimer(_hwnd, FrameTimer, (uint)Math.Max(1, wait), 0);
    }

    private void Show(CompositionDrawingSurface surface)
    {
        if (_brush is null)
        {
            // An animation keeps its own size; the compositor scales it to the monitor.
            _brush = _compositor.CreateSurfaceBrush(surface);
            WallpaperVisuals.ApplyFit(_brush, _fit);
            _visuals.Content.Brush = _brush;
        }
        else
        {
            _brush.Surface = surface;
        }
    }

    private void DisposeCache()
    {
        if (_cache is null)
        {
            return;
        }

        // The brush may still point at one of these: callers either give it another surface right away or are tearing it down.
        foreach (var cached in _cache)
        {
            cached.Surface.Dispose();
        }

        _cache = null;
        _cacheBytes = 0;
        _cachePlaying = false;
    }

    private sealed record PendingFrame(byte[] Pixels, int Width, int Height, int Index, int Count, TimeSpan Delay)
    {
        public TaskCompletionSource<bool> Presented { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed record CachedFrame(CompositionDrawingSurface Surface, TimeSpan Delay);
}

/// <summary>
/// Video: Media Foundation (through MediaPlayer) decodes on the GPU and hands frames straight to the
/// Windows compositor (DWM). Our process never touches the pixels, so there is no render loop here either.
///
/// The player draws into a surface of the video's own size and the compositor scales that to the
/// monitor. Asking the player for a smaller surface makes Media Foundation scale instead, which smears
/// colour edges (measured: see docs/BENCHMARKS.md).
/// </summary>
internal sealed class VideoRenderer : IWallpaperRenderer
{
    public const uint VideoChangedMessage = Native.WM_APP + 21;
    public const uint VideoFailedMessage = Native.WM_APP + 22;
    private const nuint NoPictureTimer = 77;
    private readonly string _name;
    private readonly int _width;
    private readonly int _height;
    private readonly FitMode _fit;
    private readonly nint _hwnd;
    private readonly MediaPlayer _player;
    private readonly MediaPlayerSurface _surface;
    private readonly WallpaperVisuals _visuals;
    private readonly CompositionSurfaceBrush _brush;
    private readonly Action<string?> _reportProblem;
    private volatile string? _failure;
    private (int Width, int Height) _videoSize;
    private bool _paused;
    private bool _disposed;

    public VideoRenderer(nint hwnd, Compositor compositor, string path, int width, int height, bool muted, FitMode fit,
        Action<string?> reportProblem)
    {
        _name = Path.GetFileName(path);
        _width = width;
        _height = height;
        _fit = fit;
        _hwnd = hwnd;
        _reportProblem = reportProblem;

        _player = new MediaPlayer
        {
            IsLoopingEnabled = true,
            IsMuted = muted,
            AutoPlay = true,
            AudioCategory = MediaPlayerAudioCategory.Media,
        };
        _player.CommandManager.IsEnabled = false; // a wallpaper must not react to media keys or show in the media flyout

        // Player events arrive on its own threads: they only post a message, the work happens on the engine thread.
        _player.MediaOpened += (_, _) => Native.PostMessageW(hwnd, VideoChangedMessage, 1, 0);
        _player.PlaybackSession.NaturalVideoSizeChanged += (_, _) => Native.PostMessageW(hwnd, VideoChangedMessage, 0, 0);
        _player.MediaFailed += (_, e) =>
        {
            Log.Error($"Video failed '{_name}': {e.Error} {e.ErrorMessage} (0x{e.ExtendedErrorCode?.HResult:X8})");
            _failure = e.Error == MediaPlayerError.SourceNotSupported || e.Error == MediaPlayerError.DecodingError
                ? $"No se puede reproducir «{_name}»: Windows no tiene el códec de este vídeo (suele pasar con HEVC/H.265)."
                : $"No se puede reproducir «{_name}» ({e.Error}).";
            Native.PostMessageW(hwnd, VideoFailedMessage, 0, 0);
        };
        _player.Source = MediaSource.CreateFromUri(new Uri(path));

        _player.SetSurfaceSize(new Windows.Foundation.Size(width, height));
        _surface = _player.GetSurface(compositor);

        _brush = compositor.CreateSurfaceBrush(_surface.CompositionSurface);
        WallpaperVisuals.ApplyFit(_brush, fit);

        _visuals = new WallpaperVisuals(hwnd, compositor);
        _visuals.Content.Brush = _brush;
    }

    public bool IsAnimated => true;

    public void SetPaused(bool paused)
    {
        if (_paused == paused)
        {
            return;
        }

        _paused = paused;
        ApplyPause();
    }

    public void SetMuted(bool muted) => _player.IsMuted = muted;

    public nint? HandleMessage(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        switch (message)
        {
            case VideoChangedMessage:
                if (wParam == 1)
                {
                    // The player starts on its own when the file opens (AutoPlay), whatever was asked before
                    // that: a pause requested while it was still opening has to be applied again here.
                    ApplyPause();
                }

                OnVideoSize(opened: wParam == 1);
                return 0;

            case VideoFailedMessage:
                if (_failure is { } failure)
                {
                    _reportProblem(failure);
                }

                return 0;

            case Native.WM_TIMER when wParam == NoPictureTimer:
                Native.KillTimer(hwnd, NoPictureTimer);
                if (_videoSize == default && _failure is null)
                {
                    Log.Error($"Video '{_name}' opened but has no picture (missing codec?)");
                    _reportProblem($"«{_name}» se abre pero no muestra imagen: Windows no tiene el códec de este vídeo (suele pasar con HEVC/H.265 o AV1).");
                }

                return 0;

            case Native.WM_ERASEBKGND:
                return 1;
            default:
                return null;
        }
    }

    public void Dispose()
    {
        _disposed = true;
        Native.KillTimer(_hwnd, NoPictureTimer);
        try
        {
            _player.Pause();
            _visuals.Dispose();
            _brush.Dispose();
            _surface.Dispose();
            _player.Dispose();
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException or InvalidOperationException)
        {
            Log.Warn($"Video cleanup '{_name}': {ex.Message}");
        }
    }

    private void ApplyPause()
    {
        if (_paused)
        {
            _player.Pause();
        }
        else
        {
            _player.Play();
        }
    }

    private void OnVideoSize(bool opened)
    {
        if (_disposed)
        {
            return;
        }

        var session = _player.PlaybackSession;
        var size = ((int)session.NaturalVideoWidth, (int)session.NaturalVideoHeight);
        if (size.Item1 <= 0 || size.Item2 <= 0)
        {
            if (opened)
            {
                // Some files report their size a moment after opening. If it never comes, there is no picture.
                Native.SetTimer(_hwnd, NoPictureTimer, 4000, 0);
            }

            return;
        }

        if (size == _videoSize)
        {
            return;
        }

        _videoSize = size;
        var (videoWidth, videoHeight) = size;
        var place = Layout.Place(videoWidth, videoHeight, _width, _height, _fit);

        // The surface keeps the video's own size, so the only scaling is the compositor's. Only a video more
        // than twice as large as the monitor can show is reduced by the player, to twice what is needed:
        // enough for the compositor to average it down cleanly without holding an 8K surface in memory.
        var needed = Math.Max((double)place.ScaledWidth / videoWidth, (double)place.ScaledHeight / videoHeight);
        var scale = _fit == FitMode.Center ? 1.0 : Math.Min(1.0, needed * 2);
        var (surfaceWidth, surfaceHeight) = ((int)Math.Round(videoWidth * scale), (int)Math.Round(videoHeight * scale));
        _player.SetSurfaceSize(new Windows.Foundation.Size(surfaceWidth, surfaceHeight));

        _reportProblem(null);
        Log.Info($"Video ready: {_name} {videoWidth}x{videoHeight} -> surface {surfaceWidth}x{surfaceHeight} -> {_width}x{_height} ({_fit})");
    }
}

internal static unsafe class CompositionInterop
{
    private static readonly Guid CompositorDesktopInteropId = new("29E691FA-4567-4DCA-B319-D0F207EB6807");

    /// <summary>Windows.UI.Composition needs a DispatcherQueue on the thread that owns the Compositor.</summary>
    public static nint EnsureDispatcherQueue()
    {
        var options = new Native.DispatcherQueueOptions
        {
            dwSize = sizeof(Native.DispatcherQueueOptions),
            threadType = 2,    // DQTYPE_THREAD_CURRENT
            apartmentType = 0, // DQTAT_COM_NONE: the thread is already STA
        };
        Marshal.ThrowExceptionForHR(Native.CreateDispatcherQueueController(options, out var controller));
        return controller;
    }

    /// <summary>ICompositorDesktopInterop::CreateDesktopWindowTarget, called through its vtable.</summary>
    public static DesktopWindowTarget CreateWindowTarget(Compositor compositor, nint hwnd)
    {
        var compositorPtr = WinRT.MarshalInspectable<Compositor>.FromManaged(compositor);
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(compositorPtr, in CompositorDesktopInteropId, out var interop));
            try
            {
                nint targetPtr;
                var create = (delegate* unmanaged[Stdcall]<nint, nint, int, nint*, int>)(*(void***)interop)[3];
                Marshal.ThrowExceptionForHR(create(interop, hwnd, 0, &targetPtr));
                try
                {
                    return DesktopWindowTarget.FromAbi(targetPtr);
                }
                finally
                {
                    Marshal.Release(targetPtr);
                }
            }
            finally
            {
                Marshal.Release(interop);
            }
        }
        finally
        {
            Marshal.Release(compositorPtr);
        }
    }
}
