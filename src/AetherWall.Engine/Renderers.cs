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
    void SetPaused(bool paused);

    void SetMuted(bool muted);

    nint? HandleMessage(nint hwnd, uint message, nuint wParam, nint lParam);
}

/// <summary>
/// Still image: decoded once (WIC, so WebP/AVIF/HEIC work when Windows has the codec), scaled to "fill"
/// the monitor, uploaded once to a GPU surface and handed to the Windows compositor. After that our
/// process does no work at all: no timers, no render loop, no repaints, no pixel copy kept in RAM.
///
/// Why not ordinary GDI painting: on the raised desktop (Windows 11 24H2+) only composition content
/// of a window placed under Progman is shown; WM_PAINT and UpdateLayeredWindow output is not.
/// Verified on 26H2 (build 26300).
/// </summary>
internal sealed class ImageRenderer : IWallpaperRenderer
{
    public const uint ImageReadyMessage = Native.WM_APP + 20;
    private readonly string _name;
    private readonly int _width;
    private readonly int _height;
    private readonly Compositor _compositor;
    private readonly ImageSurfaceFactory _surfaces;
    private readonly DesktopWindowTarget _target;
    private readonly SpriteVisual _visual;
    private CompositionDrawingSurface? _surface;
    private CompositionSurfaceBrush? _brush;
    private volatile byte[]? _decoded;

    public ImageRenderer(nint hwnd, Compositor compositor, ImageSurfaceFactory surfaces, string path, int width, int height)
    {
        _name = Path.GetFileName(path);
        _width = width;
        _height = height;
        _compositor = compositor;
        _surfaces = surfaces;

        _visual = compositor.CreateSpriteVisual();
        _visual.RelativeSizeAdjustment = Vector2.One;
        _visual.Brush = compositor.CreateColorBrush(Windows.UI.Color.FromArgb(255, 0, 0, 0));
        _target = CompositionInterop.CreateWindowTarget(compositor, hwnd);
        _target.Root = _visual;

        _ = Task.Run(async () =>
        {
            try
            {
                _decoded = await DecodeCoverAsync(path, width, height).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Error($"Cannot decode image '{_name}'", ex);
            }

            Native.PostMessageW(hwnd, ImageReadyMessage, 0, 0);
        });
    }

    public void SetPaused(bool paused)
    {
    }

    public void SetMuted(bool muted)
    {
    }

    public nint? HandleMessage(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        switch (message)
        {
            case ImageReadyMessage:
                if (_decoded is { } pixels)
                {
                    _decoded = null;
                    Present(pixels);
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
        _decoded = null;
        try
        {
            _target.Root = null;
            _target.Dispose();
            _visual.Dispose();
            _brush?.Dispose();
            _surface?.Dispose();
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException or InvalidOperationException)
        {
            Log.Warn($"Image cleanup '{_name}': {ex.Message}");
        }
    }

    private void Present(byte[] pixels)
    {
        try
        {
            _surface = _surfaces.CreateSurface(pixels, _width, _height);
            _brush = _compositor.CreateSurfaceBrush(_surface);
            _brush.Stretch = CompositionStretch.Fill;
            _visual.Brush = _brush;
            Log.Info($"Image ready: {_name} -> {_width}x{_height}");
        }
        catch (Exception ex)
        {
            Log.Error($"Cannot present image '{_name}'", ex);
        }
    }

    private static async Task<byte[]> DecodeCoverAsync(string path, int width, int height)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var stream = file.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(stream);

        var cover = Layout.Cover((int)decoder.OrientedPixelWidth, (int)decoder.OrientedPixelHeight, width, height);
        // Scaling happens before the EXIF rotation, cropping after it.
        var rotated = decoder.OrientedPixelWidth != decoder.PixelWidth;
        var transform = new BitmapTransform
        {
            ScaledWidth = (uint)(rotated ? cover.ScaledHeight : cover.ScaledWidth),
            ScaledHeight = (uint)(rotated ? cover.ScaledWidth : cover.ScaledHeight),
            InterpolationMode = BitmapInterpolationMode.Fant,
            Bounds = new BitmapBounds { X = (uint)cover.OffsetX, Y = (uint)cover.OffsetY, Width = (uint)width, Height = (uint)height },
        };
        // Premultiplied: transparent areas of a PNG end up black, which is what the root visual shows anyway.
        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
        return data.DetachPixelData();
    }
}

/// <summary>
/// Video: Media Foundation (through MediaPlayer) decodes on the GPU and hands frames straight to the
/// Windows compositor (DWM). Our process never touches the pixels, so there is no render loop here either.
/// </summary>
internal sealed class VideoRenderer : IWallpaperRenderer
{
    public const uint VideoOpenedMessage = Native.WM_APP + 21;
    private readonly string _name;
    private readonly int _width;
    private readonly int _height;
    private readonly MediaPlayer _player;
    private readonly MediaPlayerSurface _surface;
    private readonly DesktopWindowTarget _target;
    private readonly CompositionSurfaceBrush _brush;
    private bool _paused;

    public VideoRenderer(nint hwnd, Compositor compositor, string path, int width, int height, bool muted)
    {
        _name = Path.GetFileName(path);
        _width = width;
        _height = height;

        _player = new MediaPlayer
        {
            IsLoopingEnabled = true,
            IsMuted = muted,
            AutoPlay = true,
            AudioCategory = MediaPlayerAudioCategory.Media,
        };
        _player.CommandManager.IsEnabled = false; // a wallpaper must not react to media keys or show in the media flyout
        _player.MediaOpened += (_, _) => Native.PostMessageW(hwnd, VideoOpenedMessage, 0, 0);
        _player.MediaFailed += (_, e) => Log.Error($"Video failed '{_name}': {e.Error} {e.ErrorMessage} (0x{e.ExtendedErrorCode?.HResult:X8})");
        _player.Source = MediaSource.CreateFromUri(new Uri(path));

        _player.SetSurfaceSize(new Windows.Foundation.Size(width, height));
        _surface = _player.GetSurface(compositor);

        _brush = compositor.CreateSurfaceBrush(_surface.CompositionSurface);
        _brush.Stretch = CompositionStretch.UniformToFill;
        _brush.HorizontalAlignmentRatio = 0.5f;
        _brush.VerticalAlignmentRatio = 0.5f;

        var root = compositor.CreateSpriteVisual();
        root.RelativeSizeAdjustment = Vector2.One;
        root.Brush = compositor.CreateColorBrush(Windows.UI.Color.FromArgb(255, 0, 0, 0));

        var video = compositor.CreateSpriteVisual();
        video.RelativeSizeAdjustment = Vector2.One;
        video.Brush = _brush;
        root.Children.InsertAtTop(video);

        _target = CompositionInterop.CreateWindowTarget(compositor, hwnd);
        _target.Root = root;
    }

    public void SetPaused(bool paused)
    {
        if (_paused == paused)
        {
            return;
        }

        _paused = paused;
        if (paused)
        {
            _player.Pause();
        }
        else
        {
            _player.Play();
        }
    }

    public void SetMuted(bool muted) => _player.IsMuted = muted;

    public nint? HandleMessage(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        switch (message)
        {
            case VideoOpenedMessage:
                var session = _player.PlaybackSession;
                var (videoWidth, videoHeight) = ((int)session.NaturalVideoWidth, (int)session.NaturalVideoHeight);
                if (videoWidth > 0 && videoHeight > 0)
                {
                    // Give the surface the video's own shape (never larger than needed to fill the monitor),
                    // so the brush's UniformToFill crops instead of letterboxing.
                    var cover = Layout.Cover(videoWidth, videoHeight, _width, _height);
                    var scale = Math.Min(1.0, (double)cover.ScaledWidth / videoWidth);
                    _player.SetSurfaceSize(new Windows.Foundation.Size(Math.Round(videoWidth * scale), Math.Round(videoHeight * scale)));
                }

                Log.Info($"Video ready: {_name} {videoWidth}x{videoHeight} -> {_width}x{_height}");
                return 0;
            case Native.WM_ERASEBKGND:
                return 1;
            default:
                return null;
        }
    }

    public void Dispose()
    {
        try
        {
            _player.Pause();
            _target.Root = null;
            _target.Dispose();
            _brush.Dispose();
            _surface.Dispose();
            _player.Dispose();
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException or InvalidOperationException)
        {
            Log.Warn($"Video cleanup '{_name}': {ex.Message}");
        }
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
