using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace AetherWall.Engine;

/// <summary>
/// Sesión ligera de vista previa en bucle usando libmpv (renderizado software BGRA).
/// Sirve para vídeos (incluidos HEVC/WebM/AV1), GIF y WebP animados, tanto locales como remotos.
/// </summary>
public sealed unsafe class MpvPreviewSession : IDisposable
{
    private readonly string _source;
    private readonly Action _onFrameReady;
    private readonly Action<string> _onFailed;
    private readonly Lock _bufferLock = new();
    private readonly Lock _wakeupLock = new();

    private byte[] _backBuffer;
    private byte[] _frontBuffer;
    private bool _hasFrame;
    private int _frameNotified;
    private AutoResetEvent? _wakeup;
    private volatile bool _stopRequested;
    private volatile bool _disposed;

    public MpvPreviewSession(string source, int width, int height, Action onFrameReady, Action<string> onFailed)
    {
        _source = source;
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);
        _onFrameReady = onFrameReady;
        _onFailed = onFailed;

        var byteCount = Width * Height * 4;
        _backBuffer = new byte[byteCount];
        _frontBuffer = new byte[byteCount];

        if (!IsAvailable)
        {
            _onFailed("libmpv no está disponible.");
            return;
        }

        _wakeup = new AutoResetEvent(false);
        var worker = new Thread(RunLoop)
        {
            IsBackground = true,
            Name = "AetherWall.HoverPreview",
        };
        worker.Start();
    }

    public static bool IsAvailable => MpvVideoPlayer.IsAvailable;

    public int Width { get; }

    public int Height { get; }

    public bool CopyLatestFrame(byte[] destination)
    {
        var expected = Width * Height * 4;
        if (destination.Length < expected)
        {
            return false;
        }

        lock (_bufferLock)
        {
            if (!_hasFrame)
            {
                return false;
            }

            Buffer.BlockCopy(_frontBuffer, 0, destination, 0, expected);
        }

        Volatile.Write(ref _frameNotified, 0);
        return true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stopRequested = true;
        SignalWakeup();
    }

    private void SignalWakeup()
    {
        lock (_wakeupLock)
        {
            _wakeup?.Set();
        }
    }

    private void RunLoop()
    {
        nint mpv = 0;
        nint renderCtx = 0;
        GCHandle selfHandle = default;
        try
        {
            mpv = MpvVideoPlayer.MpvNative.mpv_create();
            if (mpv == 0)
            {
                if (!_stopRequested)
                {
                    _onFailed("No se pudo iniciar libmpv para la vista previa.");
                }

                return;
            }

            MpvVideoPlayer.SetOption(mpv, "vo", "libmpv");
            MpvVideoPlayer.SetOption(mpv, "ao", "null");
            MpvVideoPlayer.SetOption(mpv, "aid", "no");
            MpvVideoPlayer.SetOption(mpv, "sid", "no");
            MpvVideoPlayer.SetOption(mpv, "hwdec", "auto-copy");
            MpvVideoPlayer.SetOption(mpv, "loop-file", "inf");
            MpvVideoPlayer.SetOption(mpv, "keep-open", "no");
            MpvVideoPlayer.SetOption(mpv, "framedrop", "vo");
            MpvVideoPlayer.SetOption(mpv, "keepaspect", "yes");
            MpvVideoPlayer.SetOption(mpv, "panscan", "1.0");
            MpvVideoPlayer.SetOption(mpv, "demuxer-max-bytes", "8MiB");
            MpvVideoPlayer.SetOption(mpv, "demuxer-max-back-bytes", "2MiB");
            MpvVideoPlayer.SetOption(mpv, "vd-lavc-threads", "2");
            MpvVideoPlayer.SetOption(mpv, "config", "no");
            MpvVideoPlayer.SetOption(mpv, "load-scripts", "no");
            MpvVideoPlayer.SetOption(mpv, "osc", "no");
            MpvVideoPlayer.SetOption(mpv, "osd-level", "0");
            MpvVideoPlayer.SetOption(mpv, "ytdl", "no");
            MpvVideoPlayer.SetOption(mpv, "terminal", "no");
            MpvVideoPlayer.SetOption(mpv, "msg-level", "all=no");

            if (MpvVideoPlayer.MpvNative.mpv_initialize(mpv) < 0)
            {
                if (!_stopRequested)
                {
                    _onFailed("No se pudo inicializar el reproductor de vista previa.");
                }

                return;
            }

            selfHandle = GCHandle.Alloc(this);
            var handlePtr = GCHandle.ToIntPtr(selfHandle);
            MpvVideoPlayer.MpvNative.mpv_set_wakeup_callback(mpv, &OnWakeupCallback, handlePtr);

            renderCtx = MpvVideoPlayer.CreateSwRenderContext(mpv);
            if (renderCtx == 0)
            {
                if (!_stopRequested)
                {
                    _onFailed("No se pudo crear el renderizado de vista previa.");
                }

                return;
            }

            MpvVideoPlayer.MpvNative.mpv_render_context_set_update_callback(renderCtx, &OnUpdateCallback, handlePtr);

            if (MpvVideoPlayer.LoadFile(mpv, _source) < 0)
            {
                if (!_stopRequested)
                {
                    _onFailed("No se pudo abrir la vista previa.");
                }

                return;
            }

            var size = stackalloc int[2] { Width, Height };
            var renderParams = stackalloc MpvVideoPlayer.MpvRenderParam[5];
            var format = "bgra\0"u8;
            nint stride = Width * 4;
            var fileLoaded = false;

            while (!_stopRequested)
            {
                while (!_stopRequested)
                {
                    var ev = MpvVideoPlayer.MpvNative.mpv_wait_event(mpv, 0);
                    if (ev is null || ev->EventId == MpvVideoPlayer.MpvEventNone)
                    {
                        break;
                    }

                    if (ev->EventId == MpvVideoPlayer.MpvEventFileLoaded
                        || ev->EventId == MpvVideoPlayer.MpvEventVideoReconfig)
                    {
                        fileLoaded = true;
                    }
                    else if (ev->EventId == MpvVideoPlayer.MpvEventEndFile)
                    {
                        var data = (MpvVideoPlayer.MpvEventEndFileData*)ev->Data;
                        if (data is not null && data->Reason == MpvVideoPlayer.MpvEndFileReasonError)
                        {
                            if (!_stopRequested)
                            {
                                _onFailed("No se pudo reproducir la vista previa.");
                            }

                            return;
                        }
                    }
                }

                if (fileLoaded && !_stopRequested)
                {
                    var flags = MpvVideoPlayer.MpvNative.mpv_render_context_update(renderCtx);
                    if ((flags & MpvVideoPlayer.RenderUpdateFrame) != 0)
                    {
                        int result;
                        fixed (byte* fmtPtr = format)
                        fixed (byte* bufPtr = _backBuffer)
                        {
                            renderParams[0] = new MpvVideoPlayer.MpvRenderParam { Type = MpvVideoPlayer.RenderParamSwSize, Data = (nint)size };
                            renderParams[1] = new MpvVideoPlayer.MpvRenderParam { Type = MpvVideoPlayer.RenderParamSwFormat, Data = (nint)fmtPtr };
                            renderParams[2] = new MpvVideoPlayer.MpvRenderParam { Type = MpvVideoPlayer.RenderParamSwStride, Data = (nint)(&stride) };
                            renderParams[3] = new MpvVideoPlayer.MpvRenderParam { Type = MpvVideoPlayer.RenderParamSwPointer, Data = (nint)bufPtr };
                            renderParams[4] = new MpvVideoPlayer.MpvRenderParam { Type = MpvVideoPlayer.RenderParamInvalid, Data = 0 };
                            result = MpvVideoPlayer.MpvNative.mpv_render_context_render(renderCtx, renderParams);
                        }

                        if (result >= 0 && !_stopRequested)
                        {
                            lock (_bufferLock)
                            {
                                (_backBuffer, _frontBuffer) = (_frontBuffer, _backBuffer);
                                _hasFrame = true;
                            }

                            if (Interlocked.Exchange(ref _frameNotified, 1) == 0)
                            {
                                _onFrameReady();
                            }
                        }
                    }
                }

                if (!_stopRequested)
                {
                    _wakeup?.WaitOne(20);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Error en vista previa libmpv: {ex.Message}");
            if (!_stopRequested)
            {
                _onFailed("Error al reproducir la vista previa.");
            }
        }
        finally
        {
            if (renderCtx != 0)
            {
                MpvVideoPlayer.MpvNative.mpv_render_context_set_update_callback(renderCtx, null, 0);
                MpvVideoPlayer.MpvNative.mpv_render_context_free(renderCtx);
            }

            if (mpv != 0)
            {
                MpvVideoPlayer.MpvNative.mpv_set_wakeup_callback(mpv, null, 0);
                MpvVideoPlayer.MpvNative.mpv_terminate_destroy(mpv);
            }

            if (selfHandle.IsAllocated)
            {
                selfHandle.Free();
            }

            lock (_wakeupLock)
            {
                _wakeup?.Dispose();
                _wakeup = null;
            }
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnWakeupCallback(nint userData)
    {
        if (userData != 0 && GCHandle.FromIntPtr(userData).Target is MpvPreviewSession session)
        {
            session.SignalWakeup();
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnUpdateCallback(nint userData)
    {
        if (userData != 0 && GCHandle.FromIntPtr(userData).Target is MpvPreviewSession session)
        {
            session.SignalWakeup();
        }
    }
}
