using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Windows.Graphics.DirectX;
using Windows.UI.Composition;

namespace AetherWall.Engine;

/// <summary>
/// Turns decoded pixels into composition surfaces. Owns the one Direct3D 11 device of the engine,
/// created lazily: an engine that only plays videos never creates it.
/// </summary>
internal sealed unsafe class ImageSurfaceFactory(Compositor compositor) : IDisposable
{
    private static readonly Guid CompositorInteropId = new("25297D5C-3AD4-4C9C-B5CF-E36A38512330");
    private static readonly Guid DrawingSurfaceInteropId = new("FD04E6E3-FE0C-4C3C-AB19-A07601A576EE");
    private static readonly Guid Texture2DId = new("6F15AAF2-D208-4E89-9AB4-489535D34F9C");

    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;
    private CompositionGraphicsDevice? _graphicsDevice;

    public bool IsDeviceLost => _device is not null && _device.DeviceRemovedReason.Failure;

    /// <summary>Creates a surface of exactly width x height and fills it with BGRA pixels.</summary>
    public CompositionDrawingSurface CreateSurface(byte[] bgraPixels, int width, int height, bool opaque = false)
    {
        var surface = CreateSurface(width, height, opaque);
        Upload(surface, bgraPixels, width, height);
        return surface;
    }

    /// <summary>Creates an empty surface of exactly width x height.</summary>
    public CompositionDrawingSurface CreateSurface(int width, int height, bool opaque = false)
    {
        EnsureDevice();
        return _graphicsDevice!.CreateDrawingSurface(new Windows.Foundation.Size(width, height),
            DirectXPixelFormat.B8G8R8A8UIntNormalized,
            opaque ? DirectXAlphaMode.Ignore : DirectXAlphaMode.Premultiplied);
    }

    /// <summary>Replaces the whole content of a surface with premultiplied BGRA pixels. Engine thread only.</summary>
    public void Upload(CompositionDrawingSurface surface, byte[] bgraPixels, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(bgraPixels.Length, width * height * 4);

        var surfacePtr = WinRT.MarshalInspectable<CompositionDrawingSurface>.FromManaged(surface);
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(surfacePtr, in DrawingSurfaceInteropId, out var interop));
            try
            {
                // ICompositionDrawingSurfaceInterop: BeginDraw = slot 3, EndDraw = slot 4.
                var vtable = *(void***)interop;
                var beginDraw = (delegate* unmanaged[Stdcall]<nint, void*, Guid*, nint*, Interop.Native.POINT*, int>)vtable[3];
                var endDraw = (delegate* unmanaged[Stdcall]<nint, int>)vtable[4];

                nint texturePtr;
                Interop.Native.POINT offset;
                var textureId = Texture2DId;
                Marshal.ThrowExceptionForHR(beginDraw(interop, null, &textureId, &texturePtr, &offset));
                try
                {
                    // The surface lives inside a larger atlas texture; our pixels go at the given offset.
                    using var texture = new ID3D11Texture2D(texturePtr);
                    fixed (byte* source = bgraPixels)
                    {
                        var box = new Vortice.Mathematics.Box(offset.X, offset.Y, 0, offset.X + width, offset.Y + height, 1);
                        _context!.UpdateSubresource(texture, 0, box, (nint)source, (uint)(width * 4), 0);
                    }
                }
                finally
                {
                    Marshal.ThrowExceptionForHR(endDraw(interop));
                }
            }
            finally
            {
                Marshal.Release(interop);
            }
        }
        finally
        {
            Marshal.Release(surfacePtr);
        }
    }

    /// <summary>Drops the device so the next surface is created on a fresh one.</summary>
    public void Reset()
    {
        _graphicsDevice?.Dispose();
        _graphicsDevice = null;
        _context?.Dispose();
        _context = null;
        _device?.Dispose();
        _device = null;
    }

    public void Dispose() => Reset();

    private void EnsureDevice()
    {
        if (_device is not null)
        {
            return;
        }

        FeatureLevel[] levels = [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0];
        var result = D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport, levels, out _device, out _context);
        if (result.Failure)
        {
            // No usable GPU driver (remote session, VM): the software rasterizer is enough for a still image.
            Log.Warn($"Hardware Direct3D device unavailable (0x{result.Code:X8}); using WARP");
            D3D11.D3D11CreateDevice(null, DriverType.Warp, DeviceCreationFlags.BgraSupport, levels, out _device, out _context).CheckError();
        }

        // ICompositorInterop::CreateGraphicsDevice = slot 5.
        var compositorPtr = WinRT.MarshalInspectable<Compositor>.FromManaged(compositor);
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(compositorPtr, in CompositorInteropId, out var interop));
            try
            {
                nint graphicsDevicePtr;
                var create = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)(*(void***)interop)[5];
                Marshal.ThrowExceptionForHR(create(interop, _device!.NativePointer, &graphicsDevicePtr));
                try
                {
                    _graphicsDevice = CompositionGraphicsDevice.FromAbi(graphicsDevicePtr);
                }
                finally
                {
                    Marshal.Release(graphicsDevicePtr);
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

        Log.Info($"Direct3D device ready (feature level {_device!.FeatureLevel})");
    }
}
