using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using AetherWall.Core;
using AetherWall.Engine.Interop;
using Windows.UI.Composition;

namespace AetherWall.Engine;

/// <summary>
/// LibMPV-backed video fallback (LGPL-2.1) for codecs that Windows Media Foundation lacks
/// (such as HEVC/H.265 without the Store extension, 10-bit H.264, or uncommon MKV/AVI streams).
/// Uses hardware decoding (hwdec=auto-copy) and uploads BGRA frames directly into a Windows
/// Composition surface so it integrates identically behind desktop icons on Windows 11 24H2+.
/// </summary>
internal sealed unsafe class MpvVideoPlayer : IDisposable
{
    public const uint FrameReadyMessage = Native.WM_APP + 24;
    public const uint FailedMessage = Native.WM_APP + 25;
    public const uint ReadyMessage = Native.WM_APP + 26;

    private const int MpvFormatFlag = 3;
    private const int MpvFormatDouble = 5;
    internal const int MpvEventNone = 0;
    internal const int MpvEventEndFile = 7;
    internal const int MpvEventFileLoaded = 8;
    internal const int MpvEventVideoReconfig = 17;
    internal const int MpvEventPlaybackRestart = 21;
    internal const int MpvEndFileReasonError = 4;

    internal const int RenderParamInvalid = 0;
    private const int RenderParamApiType = 1;
    internal const int RenderParamSwSize = 17;
    internal const int RenderParamSwFormat = 18;
    internal const int RenderParamSwStride = 19;
    internal const int RenderParamSwPointer = 20;
    internal const ulong RenderUpdateFrame = 1;

    private static readonly Lazy<bool> LibraryPresent = new(ProbeLibrary);

    private readonly string _path;
    private readonly string _name;
    private readonly int _width;
    private readonly int _height;
    private readonly FitMode _fit;
    private readonly nint _hwnd;
    private readonly Compositor _compositor;
    private readonly ImageSurfaceFactory _surfaces;
    private readonly WallpaperVisuals _visuals;
    private readonly Action _onReady;
    private readonly Action<string> _onFailed;
    private readonly Lock _bufferLock = new();

    private byte[] _backBuffer = [];
    private byte[] _frontBuffer = [];
    private bool _hasPendingFrame;
    private CompositionDrawingSurface? _surface;
    private CompositionSurfaceBrush? _brush;
    private nint _videoHwnd;
    private bool _gpuHwndMode;

    private Thread? _worker;
    private AutoResetEvent? _wakeup;
    private volatile bool _stopRequested;
    private volatile bool _hasPicture;
    private volatile bool _paused;
    private volatile bool _muted;
    private volatile int _volume;
    private volatile bool _pauseDirty;
    private volatile bool _muteDirty;
    private volatile bool _volumeDirty;
    private volatile string? _failure;
    private double _savedPositionSeconds;
    private bool _deepSuspended;
    private bool _disposed;

    static MpvVideoPlayer()
    {
        NativeLibrary.SetDllImportResolver(typeof(MpvVideoPlayer).Assembly, ResolveMpvLibrary);
    }

    public MpvVideoPlayer(
        nint hwnd,
        Compositor compositor,
        ImageSurfaceFactory surfaces,
        WallpaperVisuals visuals,
        string path,
        int width,
        int height,
        bool muted,
        int volume,
        bool paused,
        FitMode fit,
        Action onReady,
        Action<string> onFailed)
    {
        _hwnd = hwnd;
        _compositor = compositor;
        _surfaces = surfaces;
        _visuals = visuals;
        _path = path;
        _name = Path.GetFileName(path);
        _width = Math.Max(1, width);
        _height = Math.Max(1, height);
        _fit = fit;
        _muted = muted;
        _volume = Math.Clamp(volume, 0, 100);
        _paused = paused;
        _onReady = onReady;
        _onFailed = onFailed;

        _videoHwnd = Native.CreateWindowExW(
            Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE,
            WindowClass.Name,
            "AetherWall LibMPV",
            Native.WS_CHILD | Native.WS_VISIBLE | Native.WS_DISABLED | Native.WS_CLIPSIBLINGS,
            0, 0, _width, _height,
            _hwnd, 0, Native.GetModuleHandleW(null), 0);
        _gpuHwndMode = _videoHwnd != 0;

        StartWorker();
    }

    /// <summary>True cuando libmpv ya ha dibujado el primer fotograma.</summary>
    public bool HasPicture => _hasPicture;

    public static bool IsAvailable => LibraryPresent.Value;

    /// <summary>Verifies that libmpv initializes and creates a software render context cleanly.</summary>
    internal static bool SmokeTestRenderContext()
    {
        if (!IsAvailable)
        {
            return false;
        }

        nint mpv = 0;
        nint renderCtx = 0;
        try
        {
            mpv = MpvNative.mpv_create();
            if (mpv == 0)
            {
                return false;
            }

            SetOption(mpv, "vo", "libmpv");
            if (MpvNative.mpv_initialize(mpv) < 0)
            {
                return false;
            }

            renderCtx = CreateSwRenderContext(mpv);
            return renderCtx != 0;
        }
        finally
        {
            if (renderCtx != 0)
            {
                MpvNative.mpv_render_context_free(renderCtx);
            }

            if (mpv != 0)
            {
                MpvNative.mpv_terminate_destroy(mpv);
            }
        }
    }

    /// <summary>
    /// Decodes a single representative BGRA frame of <paramref name="path"/> (local file or HTTPS URL) in pure software via libmpv.
    /// Used as a thumbnail fallback when Windows Explorer lacks the codec or for remote Workshop videos without a separate thumbnail.
    /// </summary>
    internal static bool CaptureFrameBgra(string path, int width, int height, out byte[] bgra, int timeoutMs = 4500)
    {
        bgra = [];
        var isRemote = path.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
        if (!IsAvailable || width <= 0 || height <= 0 || (!isRemote && !File.Exists(path)))
        {
            return false;
        }

        nint mpv = 0;
        nint renderCtx = 0;
        try
        {
            mpv = MpvNative.mpv_create();
            if (mpv == 0)
            {
                return false;
            }

            SetOption(mpv, "vo", "libmpv");
            SetOption(mpv, "ao", "null");
            SetOption(mpv, "aid", "no");
            SetOption(mpv, "sid", "no");
            SetOption(mpv, "hwdec", "no");
            SetOption(mpv, "pause", "yes");
            SetOption(mpv, "keep-open", "yes");
            SetOption(mpv, "start", "10%");
            SetOption(mpv, "hr-seek", "no");
            SetOption(mpv, "keepaspect", "yes");
            SetOption(mpv, "panscan", "1.0");
            SetOption(mpv, "config", "no");
            SetOption(mpv, "load-scripts", "no");
            SetOption(mpv, "osc", "no");
            SetOption(mpv, "osd-level", "0");
            SetOption(mpv, "ytdl", "no");
            SetOption(mpv, "terminal", "no");
            SetOption(mpv, "msg-level", "all=no");

            if (MpvNative.mpv_initialize(mpv) < 0)
            {
                return false;
            }

            renderCtx = CreateSwRenderContext(mpv);
            if (renderCtx == 0 || LoadFile(mpv, path) < 0)
            {
                return false;
            }

            var deadline = Environment.TickCount64 + timeoutMs;
            var fileLoaded = false;
            var size = stackalloc int[2] { width, height };
            var renderParams = stackalloc MpvRenderParam[5];
            while (Environment.TickCount64 < deadline)
            {
                var ev = MpvNative.mpv_wait_event(mpv, 0.04);
                if (ev is not null && ev->EventId != MpvEventNone)
                {
                    if (ev->EventId == MpvEventFileLoaded || ev->EventId == MpvEventVideoReconfig)
                    {
                        fileLoaded = true;
                    }
                    else if (ev->EventId == MpvEventEndFile)
                    {
                        var data = (MpvEventEndFileData*)ev->Data;
                        if (data is not null && data->Reason == MpvEndFileReasonError)
                        {
                            return false;
                        }
                    }
                }

                if (!fileLoaded)
                {
                    continue;
                }

                var flags = MpvNative.mpv_render_context_update(renderCtx);
                if ((flags & RenderUpdateFrame) == 0)
                {
                    continue;
                }

                var buffer = new byte[width * height * 4];
                var format = "bgra\0"u8;
                nint stride = width * 4;
                fixed (byte* fmtPtr = format)
                fixed (byte* bufPtr = buffer)
                {
                    renderParams[0] = new MpvRenderParam { Type = RenderParamSwSize, Data = (nint)size };
                    renderParams[1] = new MpvRenderParam { Type = RenderParamSwFormat, Data = (nint)fmtPtr };
                    renderParams[2] = new MpvRenderParam { Type = RenderParamSwStride, Data = (nint)(&stride) };
                    renderParams[3] = new MpvRenderParam { Type = RenderParamSwPointer, Data = (nint)bufPtr };
                    renderParams[4] = new MpvRenderParam { Type = RenderParamInvalid, Data = 0 };

                    if (MpvNative.mpv_render_context_render(renderCtx, renderParams) >= 0)
                    {
                        bgra = buffer;
                        return true;
                    }
                }
            }

            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DllNotFoundException)
        {
            Log.Warn($"LibMPV thumbnail capture failed for '{Path.GetFileName(path)}': {ex.Message}");
            return false;
        }
        finally
        {
            if (renderCtx != 0)
            {
                MpvNative.mpv_render_context_free(renderCtx);
            }

            if (mpv != 0)
            {
                MpvNative.mpv_terminate_destroy(mpv);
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
        _pauseDirty = true;
        _wakeup?.Set();
    }

    public void SetMuted(bool muted)
    {
        if (_muted == muted)
        {
            return;
        }

        _muted = muted;
        _muteDirty = true;
        _wakeup?.Set();
    }

    public void SetVolume(int volume)
    {
        var clamped = Math.Clamp(volume, 0, 100);
        if (_volume == clamped)
        {
            return;
        }

        _volume = clamped;
        _volumeDirty = true;
        _wakeup?.Set();
    }

    public void SetDeepSuspended(bool suspended)
    {
        if (_deepSuspended == suspended || _disposed)
        {
            return;
        }

        _deepSuspended = suspended;
        if (suspended)
        {
            StopWorker();
            Log.Info($"LibMPV '{_name}' deep-suspended at {TimeSpan.FromSeconds(_savedPositionSeconds):mm\\:ss} (frozen frame kept)");
        }
        else
        {
            StartWorker();
            Log.Info($"LibMPV '{_name}' resumed from deep suspend");
        }
    }

    public nint? HandleMessage(uint message)
    {
        switch (message)
        {
            case FrameReadyMessage:
                PresentFrame();
                return 0;
            case ReadyMessage:
                _onReady();
                return 0;
            case FailedMessage:
                if (_failure is { } failure)
                {
                    _onFailed(failure);
                }

                return 0;
            default:
                return null;
        }
    }

    public void Dispose()
    {
        _disposed = true;
        StopWorker();
        if (_videoHwnd != 0 && Native.IsWindow(_videoHwnd))
        {
            Native.DestroyWindow(_videoHwnd);
        }

        _videoHwnd = 0;
        try
        {
            _visuals.Content.Brush = null;
            _brush?.Dispose();
            _brush = null;
            _surface?.Dispose();
            _surface = null;
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException or InvalidOperationException)
        {
            Log.Warn($"LibMPV cleanup '{_name}': {ex.Message}");
        }
    }

    private void StartWorker()
    {
        if (_worker is not null)
        {
            return;
        }

        _stopRequested = false;
        _wakeup = new AutoResetEvent(false);
        _worker = new Thread(WorkerLoop)
        {
            IsBackground = true,
            Name = "AetherWall-LibMPV",
        };
        _worker.Start();
    }

    private void StopWorker()
    {
        if (_worker is null)
        {
            return;
        }

        _stopRequested = true;
        _wakeup?.Set();
        var finished = _worker.Join(TimeSpan.FromSeconds(3));
        _worker = null;
        if (!finished)
        {
            // libmpv todavía puede avisar desde su hilo: liberar el evento ahora cerraría el proceso.
            Log.Warn($"LibMPV is slow to stop '{_name}'");
            return;
        }

        _wakeup?.Dispose();
        _wakeup = null;
    }

    private void PresentFrame()
    {
        if (_disposed)
        {
            return;
        }

        lock (_bufferLock)
        {
            if (!_hasPendingFrame)
            {
                return;
            }

            _hasPendingFrame = false;
            _surface ??= _surfaces.CreateSurface(_width, _height, opaque: true);
            _surfaces.Upload(_surface, _frontBuffer, _width, _height);
            if (_brush is null)
            {
                _brush = _compositor.CreateSurfaceBrush(_surface);
                _brush.Stretch = CompositionStretch.Fill;
            }

            if (!ReferenceEquals(_visuals.Content.Brush, _brush))
            {
                _visuals.Content.Brush = _brush;
            }
        }
    }

    private void SignalWakeup() => _wakeup?.Set();

    private void WorkerLoop()
    {
        nint mpv = 0;
        nint renderCtx = 0;
        var selfHandle = GCHandle.Alloc(this);
        var useGpuHwnd = _gpuHwndMode && _videoHwnd != 0;

        try
        {
            mpv = MpvNative.mpv_create();
            if (mpv == 0)
            {
                ReportFailure($"No se pudo inicializar libmpv para «{_name}».");
                return;
            }

            if (useGpuHwnd)
            {
                SetOption(mpv, "wid", _videoHwnd.ToString(CultureInfo.InvariantCulture));
                SetOption(mpv, "vo", "gpu");
                SetOption(mpv, "gpu-api", "d3d11");
                SetOption(mpv, "hwdec", "auto-safe");
                SetOption(mpv, "d3d11-flip", "yes");
                SetOption(mpv, "gpu-sw", "no");
                // Evitar FBO de 16 bits por canal (rgba16f) y filtros pesados en fondos 4K: baja VRAM y GPU 3D.
                SetOption(mpv, "fbo-format", "rgba8");
                SetOption(mpv, "dither", "no");
                SetOption(mpv, "scale", "bilinear");
                SetOption(mpv, "cscale", "bilinear");
                SetOption(mpv, "dscale", "bilinear");
                SetOption(mpv, "correct-downscaling", "no");
            }
            else
            {
                SetOption(mpv, "vo", "libmpv");
                SetOption(mpv, "hwdec", "auto-copy");
                SetOption(mpv, "sw-fast", "yes");
            }

            // Limitar caché y número de hilos para reducir consumo de RAM y CPU en segundo plano.
            SetOption(mpv, "cache", "no");
            SetOption(mpv, "demuxer-max-bytes", "16MiB");
            SetOption(mpv, "demuxer-max-back-bytes", "4MiB");
            SetOption(mpv, "vd-lavc-threads", "2");
            SetOption(mpv, "config", "no");
            SetOption(mpv, "load-scripts", "no");
            SetOption(mpv, "ytdl", "no");
            SetOption(mpv, "loop-file", "inf");
            SetOption(mpv, "osc", "no");
            SetOption(mpv, "osd-level", "0");
            SetOption(mpv, "sub", "no");
            SetOption(mpv, "input-default-bindings", "no");
            SetOption(mpv, "input-vo-keyboard", "no");
            SetOption(mpv, "input-cursor", "no");
            SetOption(mpv, "video-timing-offset", "0.02");
            SetOption(mpv, "mute", _muted ? "yes" : "no");
            SetOption(mpv, "volume", _volume.ToString(CultureInfo.InvariantCulture));
            SetOption(mpv, "pause", _paused ? "yes" : "no");

            if (_savedPositionSeconds > 0.5)
            {
                SetOption(mpv, "start", _savedPositionSeconds.ToString("F2", CultureInfo.InvariantCulture));
            }

            ApplyFitOptions(mpv);

            if (MpvNative.mpv_initialize(mpv) < 0)
            {
                ReportFailure($"No se pudo arrancar libmpv para «{_name}».");
                return;
            }

            var selfPtr = GCHandle.ToIntPtr(selfHandle);
            MpvNative.mpv_set_wakeup_callback(mpv, &OnWakeupCallback, selfPtr);

            if (!useGpuHwnd)
            {
                var byteCount = _width * _height * 4;
                if (_backBuffer.Length != byteCount)
                {
                    _backBuffer = new byte[byteCount];
                    _frontBuffer = new byte[byteCount];
                }

                renderCtx = CreateSwRenderContext(mpv);
                if (renderCtx == 0)
                {
                    ReportFailure($"No se pudo crear el contexto de renderizado de libmpv para «{_name}».");
                    return;
                }

                MpvNative.mpv_render_context_set_update_callback(renderCtx, &OnUpdateCallback, selfPtr);
            }

            if (LoadFile(mpv, _path) < 0)
            {
                ReportFailure($"No se puede abrir «{_name}».");
                return;
            }

            var readyNotified = false;
            var modeLabel = useGpuHwnd ? "gpu-d3d11" : "sw-bgra";
            var stride = (nuint)(_width * 4);
            var sizeBuf = stackalloc int[2];
            sizeBuf[0] = _width;
            sizeBuf[1] = _height;
            var formatBytes = "bgr0\0"u8;
            var renderParams = stackalloc MpvRenderParam[5];

            while (!_stopRequested)
            {
                if (_pauseDirty)
                {
                    _pauseDirty = false;
                    var flag = _paused ? 1 : 0;
                    SetPropertyFlag(mpv, "pause", flag);
                }

                if (_muteDirty)
                {
                    _muteDirty = false;
                    var flag = _muted ? 1 : 0;
                    SetPropertyFlag(mpv, "mute", flag);
                }

                if (_volumeDirty)
                {
                    _volumeDirty = false;
                    SetPropertyDouble(mpv, "volume", _volume);
                }

                // Drain all pending mpv events.
                while (!_stopRequested)
                {
                    var ev = MpvNative.mpv_wait_event(mpv, 0);
                    if (ev == null || ev->EventId == MpvEventNone)
                    {
                        break;
                    }

                    if ((ev->EventId == MpvEventFileLoaded || ev->EventId == MpvEventVideoReconfig) && !readyNotified)
                    {
                        readyNotified = true;
                        Native.PostMessageW(_hwnd, ReadyMessage, 0, 0);
                        Log.Info($"LibMPV ready ({modeLabel}): {_name} -> {_width}x{_height} ({_fit})");
                    }
                    else if (ev->EventId == MpvEventPlaybackRestart)
                    {
                        _hasPicture = true;
                    }
                    else if (ev->EventId == MpvEventEndFile && ev->Data != 0)
                    {
                        var end = (MpvEventEndFileData*)ev->Data;
                        if (end->Reason == MpvEndFileReasonError)
                        {
                            ReportFailure($"No se puede reproducir «{_name}» (error de decodificación {end->Error}).");
                            return;
                        }
                    }
                }

                if (_stopRequested)
                {
                    break;
                }

                if (renderCtx != 0)
                {
                    var flags = MpvNative.mpv_render_context_update(renderCtx);
                    if ((flags & RenderUpdateFrame) != 0)
                    {
                        fixed (byte* fmtPtr = formatBytes)
                        fixed (byte* bufPtr = _backBuffer)
                        {
                            renderParams[0] = new MpvRenderParam { Type = RenderParamSwSize, Data = (nint)sizeBuf };
                            renderParams[1] = new MpvRenderParam { Type = RenderParamSwFormat, Data = (nint)fmtPtr };
                            renderParams[2] = new MpvRenderParam { Type = RenderParamSwStride, Data = (nint)(&stride) };
                            renderParams[3] = new MpvRenderParam { Type = RenderParamSwPointer, Data = (nint)bufPtr };
                            renderParams[4] = new MpvRenderParam { Type = RenderParamInvalid, Data = 0 };

                            if (MpvNative.mpv_render_context_render(renderCtx, renderParams) >= 0)
                            {
                                lock (_bufferLock)
                                {
                                    (_backBuffer, _frontBuffer) = (_frontBuffer, _backBuffer);
                                    _hasPendingFrame = true;
                                }

                                Native.PostMessageW(_hwnd, FrameReadyMessage, 0, 0);
                            }
                        }
                    }
                }

                _wakeup!.WaitOne(useGpuHwnd ? 100 : 50);
            }

            // Save playback position before terminating so deep-suspend resumes cleanly.
            double pos = 0;
            if (GetPropertyDouble(mpv, "time-pos", out pos) && pos > 0)
            {
                _savedPositionSeconds = pos;
            }
        }
        catch (Exception ex)
        {
            Log.Error($"LibMPV error '{_name}'", ex);
            ReportFailure($"No se puede reproducir «{_name}».");
        }
        finally
        {
            if (renderCtx != 0)
            {
                MpvNative.mpv_render_context_set_update_callback(renderCtx, null, 0);
                MpvNative.mpv_render_context_free(renderCtx);
            }

            if (mpv != 0)
            {
                MpvNative.mpv_set_wakeup_callback(mpv, null, 0);
                MpvNative.mpv_terminate_destroy(mpv);
            }

            if (selfHandle.IsAllocated)
            {
                selfHandle.Free();
            }
        }
    }

    private void ReportFailure(string message)
    {
        _failure = message;
        Native.PostMessageW(_hwnd, FailedMessage, 0, 0);
    }

    private void ApplyFitOptions(nint mpv)
    {
        switch (_fit)
        {
            case FitMode.Fit:
                SetOption(mpv, "keepaspect", "yes");
                SetOption(mpv, "panscan", "0.0");
                SetOption(mpv, "video-unscaled", "no");
                break;
            case FitMode.Stretch:
                SetOption(mpv, "keepaspect", "no");
                SetOption(mpv, "panscan", "0.0");
                SetOption(mpv, "video-unscaled", "no");
                break;
            case FitMode.Center:
                SetOption(mpv, "keepaspect", "yes");
                SetOption(mpv, "panscan", "0.0");
                SetOption(mpv, "video-unscaled", "yes");
                break;
            default: // FitMode.Fill
                SetOption(mpv, "keepaspect", "yes");
                SetOption(mpv, "panscan", "1.0");
                SetOption(mpv, "video-unscaled", "no");
                break;
        }
    }

    internal static nint CreateSwRenderContext(nint mpv)
    {
        var swApi = "sw\0"u8;
        fixed (byte* apiPtr = swApi)
        {
            var initParams = stackalloc MpvRenderParam[2];
            initParams[0] = new MpvRenderParam { Type = RenderParamApiType, Data = (nint)apiPtr };
            initParams[1] = new MpvRenderParam { Type = RenderParamInvalid, Data = 0 };
            nint ctx = 0;
            return MpvNative.mpv_render_context_create(&ctx, mpv, initParams) >= 0 ? ctx : 0;
        }
    }

    internal static int LoadFile(nint mpv, string path)
    {
        var cmdBytes = "loadfile\0"u8;
        var pathBytes = Encoding.UTF8.GetBytes(path + '\0');
        fixed (byte* cmdPtr = cmdBytes)
        fixed (byte* pathPtr = pathBytes)
        {
            var args = stackalloc nint[3];
            args[0] = (nint)cmdPtr;
            args[1] = (nint)pathPtr;
            args[2] = 0;
            return MpvNative.mpv_command(mpv, args);
        }
    }

    internal static void SetOption(nint mpv, string name, string value)
    {
        var nameBytes = Encoding.UTF8.GetBytes(name + '\0');
        var valBytes = Encoding.UTF8.GetBytes(value + '\0');
        fixed (byte* n = nameBytes)
        fixed (byte* v = valBytes)
        {
            MpvNative.mpv_set_option_string(mpv, n, v);
        }
    }

    private static void SetPropertyFlag(nint mpv, string name, int value)
    {
        var nameBytes = Encoding.UTF8.GetBytes(name + '\0');
        fixed (byte* n = nameBytes)
        {
            MpvNative.mpv_set_property(mpv, n, MpvFormatFlag, &value);
        }
    }

    private static void SetPropertyDouble(nint mpv, string name, double value)
    {
        var nameBytes = Encoding.UTF8.GetBytes(name + '\0');
        fixed (byte* n = nameBytes)
        {
            MpvNative.mpv_set_property(mpv, n, MpvFormatDouble, &value);
        }
    }

    private static bool GetPropertyDouble(nint mpv, string name, out double value)
    {
        double result = 0;
        var nameBytes = Encoding.UTF8.GetBytes(name + '\0');
        fixed (byte* n = nameBytes)
        {
            if (MpvNative.mpv_get_property(mpv, n, MpvFormatDouble, &result) >= 0)
            {
                value = result;
                return true;
            }
        }

        value = 0;
        return false;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnWakeupCallback(nint userData)
    {
        if (userData != 0 && GCHandle.FromIntPtr(userData).Target is MpvVideoPlayer player)
        {
            player.SignalWakeup();
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnUpdateCallback(nint userData)
    {
        if (userData != 0 && GCHandle.FromIntPtr(userData).Target is MpvVideoPlayer player)
        {
            player.SignalWakeup();
        }
    }

    private static bool ProbeLibrary()
    {
        try
        {
            return ResolveMpvLibrary("libmpv-2", typeof(MpvVideoPlayer).Assembly, null) != 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static nint ResolveMpvLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, "libmpv-2", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "libmpv", "win-x64", "libmpv-2.dll"),
            Path.Combine(AppContext.BaseDirectory, "libmpv-2.dll"),
        ];
        foreach (var path in candidates)
        {
            if (File.Exists(path) && NativeLibrary.TryLoad(path, out var handle))
            {
                return handle;
            }
        }

        return NativeLibrary.TryLoad(libraryName, assembly, searchPath, out var fallback) ? fallback : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MpvRenderParam
    {
        public int Type;
        public nint Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MpvEvent
    {
        public int EventId;
        public int Error;
        public ulong ReplyUserdata;
        public nint Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MpvEventEndFileData
    {
        public int Reason;
        public int Error;
        public long PlaylistEntryId;
        public long PlaylistInsertId;
        public int PlaylistInsertNumEntries;
    }

    internal static class MpvNative
    {
        private const string Dll = "libmpv-2";

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern nint mpv_create();

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int mpv_initialize(nint ctx);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void mpv_terminate_destroy(nint ctx);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int mpv_set_option_string(nint ctx, byte* name, byte* data);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int mpv_set_property(nint ctx, byte* name, int format, void* data);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int mpv_get_property(nint ctx, byte* name, int format, void* data);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int mpv_command(nint ctx, nint* args);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern MpvEvent* mpv_wait_event(nint ctx, double timeout);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void mpv_set_wakeup_callback(nint ctx, delegate* unmanaged[Cdecl]<nint, void> cb, nint userData);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int mpv_render_context_create(nint* res, nint mpv, MpvRenderParam* paramsArray);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void mpv_render_context_set_update_callback(nint ctx, delegate* unmanaged[Cdecl]<nint, void> cb, nint userData);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern ulong mpv_render_context_update(nint ctx);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int mpv_render_context_render(nint ctx, MpvRenderParam* paramsArray);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void mpv_render_context_free(nint ctx);
    }
}
