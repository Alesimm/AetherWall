using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using AetherWall.Core;
using AetherWall.Engine.Interop;
using Windows.Graphics.Imaging;
using Windows.Media.Core;
using Windows.Media.Editing;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;

namespace AetherWall.Engine;

internal interface IWallpaperRenderer : IDisposable
{
    /// <summary>True when the wallpaper moves, so pausing it while hidden saves work.</summary>
    bool IsAnimated { get; }

    /// <summary>True en cuanto hay una imagen de verdad que enseñar (y no el negro de mientras carga).</summary>
    bool HasPicture { get; }

    void SetPaused(bool paused);

    /// <summary>
    /// Releases heavy decoders and GPU frame caches after a long pause; recreates them on resume.
    /// Safe to call repeatedly with the same value.
    /// </summary>
    void SetDeepSuspended(bool suspended);

    void SetMuted(bool muted);
    void SetVolume(int volume);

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
/// An animated GIF or animated WebP is decoded frame by frame, at the right speed, the first time it plays.
/// Each finished frame is kept as its own GPU surface up to <see cref="_frameCacheBudgetBytes"/>; once the
/// last one is there the decoder is closed and a timer just switches surfaces.
/// </summary>
internal sealed class ImageRenderer : IWallpaperRenderer
{
    public const uint FrameReadyMessage = Native.WM_APP + 20;

    /// <summary>Default GPU memory budget for cached animation frames.</summary>
    public const long DefaultFrameCacheBudgetBytes = 384L * 1024 * 1024;

    private const nuint FrameTimer = 78;
    private readonly string _path;
    private readonly string _name;
    private readonly nint _hwnd;
    private readonly int _width;
    private readonly int _height;
    private readonly FitMode _fit;
    private readonly long _frameCacheBudgetBytes;
    private readonly Compositor _compositor;
    private readonly ImageSurfaceFactory _surfaces;
    private readonly WallpaperVisuals _visuals;
    private readonly Action<string?> _reportProblem;
    private readonly Lock _pendingLock = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    // Handed from the loading task to the engine thread, under _pendingLock.
    private PendingFrame? _pending;
    private string? _failure;

    // Engine thread only.
    private CancellationTokenSource _stop = new();
    private CompositionDrawingSurface? _surface;   // the still, or the one surface reused while decoding as it plays
    private CompositionSurfaceBrush? _brush;
    private CompositionDrawingSurface? _frozenSurface; // single frame kept visible during deep suspend
    private CompositionSurfaceBrush? _frozenBrush;
    private List<CachedFrame>? _cache = [];        // null once the animation turned out not to fit the budget
    private long _cacheBytes;
    private bool _cachePlaying;                    // every frame is on the GPU: no decoder, just the timer
    private int _cacheIndex;
    private TimeSpan _due;
    private bool _paused;
    private bool _deepSuspended;

    private volatile bool _animated;
    private volatile TaskCompletionSource _resume = Completed();

    public ImageRenderer(nint hwnd, Compositor compositor, ImageSurfaceFactory surfaces, string path, int width, int height,
        FitMode fit, Action<string?> reportProblem, long frameCacheBudgetBytes = DefaultFrameCacheBudgetBytes)
    {
        _path = path;
        _name = Path.GetFileName(path);
        _hwnd = hwnd;
        _width = width;
        _height = height;
        _fit = fit;
        _frameCacheBudgetBytes = frameCacheBudgetBytes;
        _compositor = compositor;
        _surfaces = surfaces;
        _reportProblem = reportProblem;
        _visuals = new WallpaperVisuals(hwnd, compositor);

        StartLoading();
    }

    public bool IsAnimated => _animated;

    public bool HasPicture => _brush is not null || _frozenBrush is not null;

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
            if (_cachePlaying && !_deepSuspended)
            {
                _due = _clock.Elapsed;
                ScheduleNextFrame(_cache![_cacheIndex].Delay);
            }
        }
    }

    public void SetDeepSuspended(bool suspended)
    {
        if (!_animated || _deepSuspended == suspended)
        {
            return;
        }

        _deepSuspended = suspended;
        if (suspended)
        {
            PreserveFrozenFrame();
            StopLoadingAndReleaseSurfaces(keepFrozen: true);
            Log.Info($"Animated image '{_name}' deep-suspended (GPU frame cache released; paused frame kept)");
        }
        else
        {
            _cache = [];
            _cacheBytes = 0;
            _cachePlaying = false;
            _cacheIndex = 0;
            StartLoading();
            Log.Info($"Animated image '{_name}' resumed from deep suspend");
        }
    }

    public void SetMuted(bool muted)
    {
    }

    public void SetVolume(int volume)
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
        StopLoadingAndReleaseSurfaces(keepFrozen: false);
        try
        {
            _visuals.Dispose();
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException or InvalidOperationException)
        {
            Log.Warn($"Image cleanup '{_name}': {ex.Message}");
        }
    }

    private void StartLoading()
    {
        _stop = new CancellationTokenSource();
        var token = _stop.Token;
        _ = Task.Run(() => LoadAsync(_path, token));
    }

    private void PreserveFrozenFrame()
    {
        if (_frozenSurface is not null)
        {
            return;
        }

        if (_cache is { Count: > 0 } && _cacheIndex < _cache.Count)
        {
            _frozenSurface = _cache[_cacheIndex].Surface;
            _cache.RemoveAt(_cacheIndex);
        }
        else if (_surface is not null)
        {
            _frozenSurface = _surface;
            _surface = null;
        }

        if (_frozenSurface is not null)
        {
            _frozenBrush = _compositor.CreateSurfaceBrush(_frozenSurface);
            WallpaperVisuals.ApplyFit(_frozenBrush, _fit);
            _visuals.Content.Brush = _frozenBrush;
        }
    }

    private void ReleaseFrozenFrame()
    {
        _frozenBrush?.Dispose();
        _frozenBrush = null;
        _frozenSurface?.Dispose();
        _frozenSurface = null;
    }

    private void StopLoadingAndReleaseSurfaces(bool keepFrozen)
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
            if (!keepFrozen)
            {
                _visuals.Content.Brush = null;
                ReleaseFrozenFrame();
            }

            DisposeCache();
            _brush?.Dispose();
            _brush = null;
            _surface?.Dispose();
            _surface = null;
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException or InvalidOperationException)
        {
            Log.Warn($"Image release '{_name}': {ex.Message}");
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
            if (MediaFormats.MayBeAnimated(path)
                && await WebpAnimatedImage.TryOpenAsync(path, stop).ConfigureAwait(false) is { } webpAnim)
            {
                Log.Info($"Animated WebP: {_name} {webpAnim.Width}x{webpAnim.Height}, {webpAnim.FrameCount} frames -> {_width}x{_height} ({_fit})");
                _animated = true;
                await PlayAsync(webpAnim, stop).ConfigureAwait(false);
                return;
            }

            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var stream = file.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(stream);

            if (MediaFormats.MayBeAnimated(path) && await AnimatedImage.TryCreateAsync(decoder).ConfigureAwait(false) is { } animation)
            {
                Log.Info($"Animated GIF: {_name} {animation.Width}x{animation.Height}, {animation.FrameCount} frames -> {_width}x{_height} ({_fit})");
                _animated = true;
                await PlayAsync(animation, stop).ConfigureAwait(false);
                return;
            }

            var pixels = await StillImage.RenderAsync(decoder, _width, _height, _fit).ConfigureAwait(false);
            Log.Info($"Image ready: {_name} {decoder.OrientedPixelWidth}x{decoder.OrientedPixelHeight} -> {_width}x{_height} ({_fit})");
            await PublishAsync(new PendingFrame(pixels, _width, _height, 0, 1, TimeSpan.Zero), stop).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The wallpaper was replaced or deep-suspended while loading.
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
    private async Task PlayAsync(IAnimatedFrames animation, CancellationToken stop)
    {
        var (targetW, targetH) = BgraResampler.ComputeAnimatedTargetSize(animation.Width, animation.Height, _width, _height, _fit);
        var scaleFrames = targetW != animation.Width || targetH != animation.Height;
        var scaledPixels = scaleFrames ? new byte[targetW * targetH * 4] : null;
        if (scaleFrames)
        {
            Log.Info($"Animated image '{_name}': scaling frames {animation.Width}x{animation.Height} -> {targetW}x{targetH} ({_fit})");
        }

        var due = TimeSpan.Zero;
        var started = false;
        while (!stop.IsCancellationRequested)
        {
            if (started) // el primer fotograma se enseña aunque esté en pausa
            {
                await _resume.Task.ConfigureAwait(false); // paused: nothing is decoded, nothing is uploaded
            }

            started = true;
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

            byte[] framePixels;
            if (scaledPixels is not null)
            {
                BgraResampler.Downscale(animation.Canvas, animation.Width, animation.Height, scaledPixels, targetW, targetH);
                framePixels = scaledPixels;
            }
            else
            {
                framePixels = animation.Canvas;
            }

            // The canvas/buffer is reused for the next frame, so wait until this one has been copied to the GPU.
            var frame = new PendingFrame(framePixels, targetW, targetH, index, animation.FrameCount, delay);
            if (!await PublishAsync(frame, stop).ConfigureAwait(false))
            {
                return; // every frame is cached on the GPU: the file is closed on the way out
            }

            due += delay;
        }
    }

    /// <summary>Hands a frame to the engine thread. Completes with false when no more frames are wanted.</summary>
    private Task<bool> PublishAsync(PendingFrame frame, CancellationToken stop)
    {
        lock (_pendingLock)
        {
            if (stop.IsCancellationRequested)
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

        if (_deepSuspended)
        {
            frame.Presented.TrySetResult(false);
            return;
        }

        var wantMore = true;
        try
        {
            wantMore = _animated ? PresentAnimationFrame(frame) : PresentStill(frame);
            _reportProblem(null);
        }
        catch (Exception ex)
        {
            Log.Error($"Cannot present image '{_name}'", ex);
            wantMore = false;
            _reportProblem($"No se puede mostrar «{_name}» en esta pantalla.");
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
        if (_cache is not null && _cacheBytes + bytes > _frameCacheBudgetBytes)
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
        if (!_cachePlaying || _paused || _deepSuspended || _cache is null || _stop.IsCancellationRequested)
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
            ReleaseFrozenFrame();
        }
        else
        {
            _brush.Surface = surface;
            if (!ReferenceEquals(_visuals.Content.Brush, _brush))
            {
                _visuals.Content.Brush = _brush;
                ReleaseFrozenFrame();
            }
        }
    }

    private void DisposeCache()
    {
        if (_cache is null)
        {
            return;
        }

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
/// Windows compositor (DWM). Automatically falls back to LibMPV (<see cref="MpvVideoPlayer"/>) when
/// Windows lacks the codec (such as HEVC/H.265 without the Store extension).
/// Supports deep suspend without turning the wallpaper black by keeping a frozen paused frame until resumed.
/// </summary>
internal sealed class VideoRenderer : IWallpaperRenderer
{
    public const uint VideoChangedMessage = Native.WM_APP + 21;
    public const uint VideoFailedMessage = Native.WM_APP + 22;
    public const uint FrozenFrameMessage = Native.WM_APP + 23;
    private const nuint NoPictureTimer = 77;
    private readonly string _path;
    private readonly string _name;
    private readonly int _width;
    private readonly int _height;
    private readonly FitMode _fit;
    private readonly nint _hwnd;
    private readonly Compositor _compositor;
    private readonly ImageSurfaceFactory _surfaces;
    private readonly WallpaperVisuals _visuals;
    private readonly Action<string?> _reportProblem;
    private readonly Lock _frozenLock = new();
    private MediaPlayer? _player;
    private MediaPlayerSurface? _surface;
    private CompositionSurfaceBrush? _brush;
    private MpvVideoPlayer? _mpv;
    private CompositionDrawingSurface? _frozenSurface;
    private CompositionSurfaceBrush? _frozenBrush;
    private byte[]? _pendingFrozenPixels;
    private CancellationTokenSource? _frozenCts;
    private volatile string? _failure;
    private (int Width, int Height) _videoSize;
    private TimeSpan _savedPosition;
    private bool _muted;
    private int _volume;
    private bool _paused;
    private bool _deepSuspended;
    private bool _disposed;

    public VideoRenderer(nint hwnd, Compositor compositor, ImageSurfaceFactory surfaces, string path, int width, int height,
        bool muted, int volume, FitMode fit, Action<string?> reportProblem)
    {
        _path = path;
        _name = Path.GetFileName(path);
        _width = width;
        _height = height;
        _fit = fit;
        _hwnd = hwnd;
        _compositor = compositor;
        _surfaces = surfaces;
        _muted = muted;
        _volume = Math.Clamp(volume, 0, 100);
        _reportProblem = reportProblem;
        _visuals = new WallpaperVisuals(hwnd, compositor);

        CreatePlayer();
    }

    public bool IsAnimated => true;

    public bool HasPicture
    {
        get
        {
            if (_mpv is not null || _frozenBrush is not null)
            {
                return _frozenBrush is not null || _mpv!.HasPicture;
            }

            if (_player is null || _videoSize == default)
            {
                return false;
            }

            try
            {
                // El tamaño se sabe antes de que se dibuje nada; si el tiempo avanza, ya hay fotogramas.
                return _paused || _player.PlaybackSession.Position > TimeSpan.Zero;
            }
            catch (Exception ex) when (ex is COMException or ObjectDisposedException or InvalidOperationException)
            {
                return false;
            }
        }
    }

    public void SetPaused(bool paused)
    {
        if (_paused == paused)
        {
            return;
        }

        _paused = paused;
        if (_mpv is not null)
        {
            _mpv.SetPaused(paused);
            return;
        }

        ApplyPause();
    }

    public void SetDeepSuspended(bool suspended)
    {
        if (_deepSuspended == suspended || _disposed)
        {
            return;
        }

        _deepSuspended = suspended;
        if (_mpv is not null)
        {
            _mpv.SetDeepSuspended(suspended);
            return;
        }

        if (suspended)
        {
            if (_player is not null)
            {
                try
                {
                    _savedPosition = _player.PlaybackSession.Position;
                }
                catch (Exception ex) when (ex is COMException or ObjectDisposedException or InvalidOperationException)
                {
                    _savedPosition = TimeSpan.Zero;
                }
            }

            StartFrozenFrameCapture(_savedPosition);
            ReleasePlayer(keepFrozen: true);
            Log.Info($"Video '{_name}' deep-suspended at {_savedPosition:mm\\:ss} (player released; frozen frame kept)");
        }
        else
        {
            CreatePlayer();
            Log.Info($"Video '{_name}' resumed from deep suspend");
        }
    }

    public void SetMuted(bool muted)
    {
        _muted = muted;
        if (_mpv is not null)
        {
            _mpv.SetMuted(muted);
            return;
        }

        if (_player is not null)
        {
            _player.IsMuted = muted;
        }
    }

    public void SetVolume(int volume)
    {
        _volume = Math.Clamp(volume, 0, 100);
        if (_mpv is not null)
        {
            _mpv.SetVolume(_volume);
            return;
        }

        if (_player is not null)
        {
            _player.Volume = _volume / 100.0;
        }
    }

    public nint? HandleMessage(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        if (_mpv is not null && _mpv.HandleMessage(message) is { } mpvResult)
        {
            return mpvResult;
        }

        switch (message)
        {
            case VideoChangedMessage:
                if (_deepSuspended || _player is null)
                {
                    return 0;
                }

                if (wParam == 1)
                {
                    if (_savedPosition > TimeSpan.Zero)
                    {
                        try
                        {
                            _player.PlaybackSession.Position = _savedPosition;
                        }
                        catch (Exception ex) when (ex is COMException or InvalidOperationException)
                        {
                        }

                        _savedPosition = TimeSpan.Zero;
                    }

                    // The player starts on its own when the file opens (AutoPlay), whatever was asked before
                    // that: a pause requested while it was still opening has to be applied again here.
                    ApplyPause();
                }

                OnVideoSize(opened: wParam == 1);
                return 0;

            case FrozenFrameMessage:
                PresentFrozenFrame();
                return 0;

            case VideoFailedMessage:
                if (_mpv is null && SwitchToMpvFallback("MediaFailed"))
                {
                    return 0;
                }

                if (_failure is { } failure)
                {
                    _reportProblem(failure);
                }

                return 0;

            case Native.WM_TIMER when wParam == NoPictureTimer:
                Native.KillTimer(hwnd, NoPictureTimer);
                if (_videoSize == default && _failure is null && !_deepSuspended && _mpv is null)
                {
                    if (SwitchToMpvFallback("NoPicture"))
                    {
                        return 0;
                    }

                    var codec = VideoCodecProbe.Inspect(_path);
                    var detail = codec is not null
                        ? $"usa el códec {codec.Name}, pero Windows no tiene instalado el decodificador correspondiente."
                        : "Windows no tiene el códec de este vídeo (suele pasar con HEVC/H.265, 10-bit o AV1).";
                    Log.Error($"Video '{_name}' opened but has no picture (codec: {codec?.Name ?? "unknown"})");
                    _reportProblem($"«{_name}» se abre pero no muestra imagen: {detail}");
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
        _frozenCts?.Cancel();
        _frozenCts?.Dispose();
        _frozenCts = null;
        _mpv?.Dispose();
        _mpv = null;
        ReleasePlayer(keepFrozen: false);
        try
        {
            _visuals.Dispose();
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException or InvalidOperationException)
        {
            Log.Warn($"Video cleanup '{_name}': {ex.Message}");
        }
    }

    private bool SwitchToMpvFallback(string reason)
    {
        if (_disposed || _deepSuspended || !MpvVideoPlayer.IsAvailable)
        {
            return false;
        }

        Log.Info($"Switching '{_name}' to LibMPV fallback ({reason})");
        _failure = null;
        ReleasePlayer(keepFrozen: true);
        _mpv = new MpvVideoPlayer(
            _hwnd,
            _compositor,
            _surfaces,
            _visuals,
            _path,
            _width,
            _height,
            _muted,
            _volume,
            _paused,
            _fit,
            onReady: () =>
            {
                ReleaseFrozenFrame();
                _reportProblem(null);
            },
            onFailed: msg => _reportProblem(msg));
        return true;
    }

    private void CreatePlayer()
    {
        _videoSize = default;
        _failure = null;

        var player = new MediaPlayer
        {
            IsLoopingEnabled = true,
            IsMuted = _muted,
            Volume = _volume / 100.0,
            AutoPlay = !_paused,
            AudioCategory = MediaPlayerAudioCategory.Media,
        };
        player.CommandManager.IsEnabled = false;

        player.MediaOpened += (_, _) => Native.PostMessageW(_hwnd, VideoChangedMessage, 1, 0);
        player.PlaybackSession.NaturalVideoSizeChanged += (_, _) => Native.PostMessageW(_hwnd, VideoChangedMessage, 0, 0);
        player.MediaFailed += (_, e) =>
        {
            var codec = VideoCodecProbe.Inspect(_path);
            Log.Error($"Video failed '{_name}' (codec: {codec?.Name ?? "unknown"}): {e.Error} {e.ErrorMessage} (0x{e.ExtendedErrorCode?.HResult:X8})");
            _failure = e.Error is MediaPlayerError.SourceNotSupported or MediaPlayerError.DecodingError
                ? codec is not null
                    ? $"No se puede reproducir «{_name}»: usa {codec.Name} y Windows no tiene el códec o formato soportado."
                    : $"No se puede reproducir «{_name}»: Windows no tiene el códec de este vídeo (suele pasar con HEVC/H.265)."
                : $"No se puede reproducir «{_name}» ({e.Error}).";
            Native.PostMessageW(_hwnd, VideoFailedMessage, 0, 0);
        };
        try
        {
            player.Source = MediaSource.CreateFromUri(new Uri(_path));
            player.SetSurfaceSize(new Windows.Foundation.Size(_width, _height));
            var surface = player.GetSurface(_compositor);
            var brush = _compositor.CreateSurfaceBrush(surface.CompositionSurface);
            WallpaperVisuals.ApplyFit(brush, _fit);

            _player = player;
            _surface = surface;
            _brush = brush;
            if (_frozenBrush is null)
            {
                _visuals.Content.Brush = brush;
            }
        }
        catch (Exception ex) when (ex is COMException or UriFormatException or InvalidOperationException)
        {
            player.Dispose();
            Log.Error($"Cannot initialize video '{_name}'", ex);
            if (!SwitchToMpvFallback("InitException"))
            {
                _failure = $"No se puede abrir «{_name}».";
                _reportProblem(_failure);
            }
        }
    }

    private void ReleasePlayer(bool keepFrozen)
    {
        Native.KillTimer(_hwnd, NoPictureTimer);
        try
        {
            _player?.Pause();
            if (!keepFrozen)
            {
                _visuals.Content.Brush = null;
                ReleaseFrozenFrame();
            }

            _brush?.Dispose();
            _brush = null;
            _surface?.Dispose();
            _surface = null;
            _player?.Dispose();
            _player = null;
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException or InvalidOperationException)
        {
            Log.Warn($"Video release '{_name}': {ex.Message}");
        }
    }

    private void StartFrozenFrameCapture(TimeSpan position)
    {
        if (_frozenSurface is not null)
        {
            return;
        }

        _frozenCts?.Cancel();
        _frozenCts?.Dispose();
        _frozenCts = new CancellationTokenSource();
        var token = _frozenCts.Token;
        _ = Task.Run(() => CaptureFrozenFrameAsync(position, token), token);
    }

    private async Task CaptureFrozenFrameAsync(TimeSpan position, CancellationToken ct)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(_path);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            var clip = await MediaClip.CreateFromFileAsync(file);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            var comp = new MediaComposition();
            comp.Clips.Add(clip);
            using var thumb = await comp.GetThumbnailAsync(position, _width, _height, VideoFramePrecision.NearestKeyFrame);
            if (ct.IsCancellationRequested || thumb is null)
            {
                return;
            }

            var decoder = await BitmapDecoder.CreateAsync(thumb);
            var pixels = await StillImage.RenderAsync(decoder, _width, _height, _fit).ConfigureAwait(false);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            lock (_frozenLock)
            {
                _pendingFrozenPixels = pixels;
            }

            Native.PostMessageW(_hwnd, FrozenFrameMessage, 0, 0);
        }
        catch (Exception)
        {
            // Best effort only: if Windows cannot snapshot the file, deep suspend still saves memory.
        }
    }

    private void PresentFrozenFrame()
    {
        byte[]? pixels;
        lock (_frozenLock)
        {
            (pixels, _pendingFrozenPixels) = (_pendingFrozenPixels, null);
        }

        if (pixels is null || _disposed || (!_deepSuspended && _videoSize != default))
        {
            return;
        }

        try
        {
            ReleaseFrozenFrame();
            _frozenSurface = _surfaces.CreateSurface(pixels, _width, _height);
            _frozenBrush = _compositor.CreateSurfaceBrush(_frozenSurface);
            _frozenBrush.Stretch = CompositionStretch.Fill;
            _visuals.Content.Brush = _frozenBrush;
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException or InvalidOperationException)
        {
            Log.Warn($"Frozen frame '{_name}': {ex.Message}");
        }
    }

    private void ReleaseFrozenFrame()
    {
        _frozenCts?.Cancel();
        _frozenBrush?.Dispose();
        _frozenBrush = null;
        _frozenSurface?.Dispose();
        _frozenSurface = null;
    }

    private void ApplyPause()
    {
        if (_player is null)
        {
            return;
        }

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
        if (_disposed || _player is null)
        {
            return;
        }

        var session = _player.PlaybackSession;
        var size = ((int)session.NaturalVideoWidth, (int)session.NaturalVideoHeight);
        if (size.Item1 <= 0 || size.Item2 <= 0)
        {
            if (opened)
            {
                Native.SetTimer(_hwnd, NoPictureTimer, 4000, 0);
            }

            return;
        }

        if (size == _videoSize)
        {
            return;
        }

        _videoSize = size;
        Native.KillTimer(_hwnd, NoPictureTimer);
        var (videoWidth, videoHeight) = size;
        var place = Layout.Place(videoWidth, videoHeight, _width, _height, _fit);

        var needed = Math.Max((double)place.ScaledWidth / videoWidth, (double)place.ScaledHeight / videoHeight);
        var scale = _fit == FitMode.Center ? 1.0 : Math.Min(1.0, needed * 2);
        var (surfaceWidth, surfaceHeight) = ((int)Math.Round(videoWidth * scale), (int)Math.Round(videoHeight * scale));
        _player.SetSurfaceSize(new Windows.Foundation.Size(surfaceWidth, surfaceHeight));

        if (_brush is not null && !ReferenceEquals(_visuals.Content.Brush, _brush))
        {
            _visuals.Content.Brush = _brush;
        }

        ReleaseFrozenFrame();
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
