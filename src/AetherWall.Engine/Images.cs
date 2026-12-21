using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using AetherWall.Core;
using Windows.Graphics.Imaging;

namespace AetherWall.Engine;

/// <summary>
/// Still images, decoded by Windows (WIC), so WebP, AVIF and HEIC work when Windows has the codec.
/// The picture is scaled once, on the CPU, with a filter chosen for the direction of the change, to
/// exactly the pixels of the monitor. Nothing scales it again afterwards.
/// </summary>
internal static class StillImage
{
    /// <summary>Renders the file to a width x height buffer of premultiplied BGRA. Bars, if any, are transparent.</summary>
    public static async Task<byte[]> DecodeAsync(string path, int width, int height, FitMode fit)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var stream = file.AsRandomAccessStream();
        return await RenderAsync(await BitmapDecoder.CreateAsync(stream), width, height, fit).ConfigureAwait(false);
    }

    public static async Task<byte[]> RenderAsync(BitmapDecoder decoder, int width, int height, FitMode fit)
    {
        var (sourceWidth, sourceHeight) = ((int)decoder.OrientedPixelWidth, (int)decoder.OrientedPixelHeight);
        var place = Layout.Place(sourceWidth, sourceHeight, width, height, fit);

        // WIC scales before it applies the EXIF rotation and crops after it: the scaled size is given
        // in the file's own orientation, the crop in the orientation the user sees.
        var sideways = await IsSidewaysAsync(decoder).ConfigureAwait(false);
        var enlarging = place.ScaledWidth > sourceWidth || place.ScaledHeight > sourceHeight;
        var transform = new BitmapTransform
        {
            ScaledWidth = (uint)(sideways ? place.ScaledHeight : place.ScaledWidth),
            ScaledHeight = (uint)(sideways ? place.ScaledWidth : place.ScaledHeight),
            // Fant averages every source pixel that lands on a destination pixel: no aliasing when shrinking.
            // It is blocky when enlarging, where bicubic is the better filter.
            InterpolationMode = enlarging ? BitmapInterpolationMode.Cubic : BitmapInterpolationMode.Fant,
            Bounds = new BitmapBounds
            {
                X = (uint)place.Source.Left,
                Y = (uint)place.Source.Top,
                Width = (uint)place.Source.Width,
                Height = (uint)place.Source.Height,
            },
        };

        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
        var pixels = data.DetachPixelData();
        if (place.CoversTarget(width, height))
        {
            return pixels;
        }

        var canvas = new byte[width * height * 4];
        var rowBytes = place.Dest.Width * 4;
        for (var y = 0; y < place.Dest.Height; y++)
        {
            Buffer.BlockCopy(pixels, y * rowBytes, canvas, (((place.Dest.Top + y) * width) + place.Dest.Left) * 4, rowBytes);
        }

        return canvas;
    }

    // Array explícito (no expresión de colección) para compatibilidad CCW de CsWinRT en NativeAOT.
    private static readonly string[] OrientationProperties = ["System.Photo.Orientation"];

    /// <summary>True when the EXIF orientation turns the picture by 90 or 270 degrees.</summary>
    private static async Task<bool> IsSidewaysAsync(BitmapDecoder decoder)
    {
        try
        {
            var properties = await decoder.BitmapProperties.GetPropertiesAsync(OrientationProperties);
            if (properties.TryGetValue("System.Photo.Orientation", out var value) && value.Value is not null)
            {
                return Convert.ToInt32(value.Value, CultureInfo.InvariantCulture) is >= 5 and <= 8;
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or FormatException or NotSupportedException)
        {
            // The codec has no metadata support: fall through to the size comparison.
        }

        return decoder.OrientedPixelWidth != decoder.PixelWidth;
    }
}

/// <summary>
/// An animated GIF, played frame by frame at its own size. Only the frame being shown is kept in
/// memory: a long GIF costs the same as a short one.
///
/// A GIF frame is not a picture: it is a patch drawn over the previous frames, with rules about what
/// to erase first. <see cref="RenderNextAsync"/> applies those rules and leaves the finished picture
/// in <see cref="Canvas"/>.
/// </summary>
internal sealed class AnimatedImage : IAnimatedFrames
{
    private const int DisposeToBackground = 2, DisposeToPrevious = 3;
    private readonly BitmapDecoder _decoder;
    private readonly FrameInfo?[] _frames;
    private byte[] _patch = [];
    private byte[]? _previous;
    private int _next;

    private AnimatedImage(BitmapDecoder decoder, int width, int height)
    {
        _decoder = decoder;
        Width = width;
        Height = height;
        FrameCount = (int)decoder.FrameCount;
        _frames = new FrameInfo?[FrameCount];
        Canvas = new byte[width * height * 4];
    }

    public int Width { get; }

    public int Height { get; }

    public int FrameCount { get; }

    /// <summary>Index of the frame the next call to <see cref="RenderNextAsync"/> will draw.</summary>
    public int NextIndex => _next;

    /// <summary>The current frame, complete: premultiplied BGRA, Width x Height, transparent where the GIF is.</summary>
    public byte[] Canvas { get; }

    // Arrays explícitos (no expresiones de colección) para compatibilidad CCW de CsWinRT en NativeAOT.
    private static readonly string[] GifScreenProperties = ["/logscrdesc/Width", "/logscrdesc/Height"];
    private static readonly string[] GifFrameProperties = ["/imgdesc/Left", "/imgdesc/Top", "/grctlext/Delay", "/grctlext/Disposal"];

    /// <summary>Returns null when the file is not an animation (one frame, or a format we cannot animate).</summary>
    public static async Task<AnimatedImage?> TryCreateAsync(BitmapDecoder decoder)
    {
        if (decoder.FrameCount < 2 || decoder.DecoderInformation.CodecId != BitmapDecoder.GifDecoderId)
        {
            return null;
        }

        var (width, height) = ((int)decoder.PixelWidth, (int)decoder.PixelHeight);
        try
        {
            var screen = await decoder.BitmapContainerProperties.GetPropertiesAsync(GifScreenProperties);
            width = ReadInt(screen, "/logscrdesc/Width", width);
            height = ReadInt(screen, "/logscrdesc/Height", height);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // No logical screen descriptor (or WinRT metadata projection unavailable in NativeAOT): use frame size.
        }

        return width > 0 && height > 0 ? new AnimatedImage(decoder, width, height) : null;
    }

    /// <summary>Draws the next frame into <see cref="Canvas"/> and returns how long it stays on screen.</summary>
    public async Task<TimeSpan> RenderNextAsync()
    {
        var index = _next;
        _next = (_next + 1) % FrameCount;

        var frame = await _decoder.GetFrameAsync((uint)index);
        var info = _frames[index] ??= await ReadInfoAsync(frame).ConfigureAwait(false);

        if (index == 0)
        {
            Array.Clear(Canvas); // every loop starts from an empty picture
        }
        else if (_frames[index - 1] is { } before)
        {
            if (before.Disposal == DisposeToBackground)
            {
                ClearRect(before.Left, before.Top, before.Width, before.Height);
            }
            else if (before.Disposal == DisposeToPrevious && _previous is not null)
            {
                Buffer.BlockCopy(_previous, 0, Canvas, 0, Canvas.Length);
            }
        }

        if (info.Disposal == DisposeToPrevious)
        {
            _previous ??= new byte[Canvas.Length];
            Buffer.BlockCopy(Canvas, 0, _previous, 0, Canvas.Length);
        }

        using (var bitmap = await frame.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied))
        {
            var needed = bitmap.PixelWidth * bitmap.PixelHeight * 4;
            if (_patch.Length < needed)
            {
                _patch = new byte[needed];
            }

            bitmap.CopyToBuffer(_patch.AsBuffer(0, needed, needed));
            DrawPatch(info.Left, info.Top, bitmap.PixelWidth, bitmap.PixelHeight);
        }

        return info.Delay;
    }

    private static async Task<FrameInfo> ReadInfoAsync(BitmapFrame frame)
    {
        int left = 0, top = 0, delay = 0, disposal = 0;
        try
        {
            var p = await frame.BitmapProperties.GetPropertiesAsync(GifFrameProperties);
            left = ReadInt(p, "/imgdesc/Left", 0);
            top = ReadInt(p, "/imgdesc/Top", 0);
            delay = ReadInt(p, "/grctlext/Delay", 0);
            disposal = ReadInt(p, "/grctlext/Disposal", 0);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // Frame without metadata (or WinRT metadata projection unavailable in NativeAOT): full picture, default speed.
        }

        // The delay is stored in hundredths of a second. Like browsers do, anything faster than 50 fps
        // (usually a file that forgot to set it) plays at 10 fps.
        var time = delay < 2 ? TimeSpan.FromMilliseconds(100) : TimeSpan.FromMilliseconds(delay * 10);
        return new FrameInfo(left, top, (int)frame.PixelWidth, (int)frame.PixelHeight, time, disposal);
    }

    private static int ReadInt(BitmapPropertySet properties, string key, int fallback) =>
        properties.TryGetValue(key, out var value) && value.Value is not null
            ? Convert.ToInt32(value.Value, CultureInfo.InvariantCulture)
            : fallback;

    /// <summary>Copies the patch over the canvas, skipping its transparent pixels (GIF alpha is all or nothing).</summary>
    private void DrawPatch(int left, int top, int patchWidth, int patchHeight)
    {
        var canvas = MemoryMarshal.Cast<byte, uint>(Canvas.AsSpan());
        var patch = MemoryMarshal.Cast<byte, uint>(_patch.AsSpan(0, patchWidth * patchHeight * 4));

        var (x0, y0) = (Math.Max(0, left), Math.Max(0, top));
        var (x1, y1) = (Math.Min(Width, left + patchWidth), Math.Min(Height, top + patchHeight));
        for (var y = y0; y < y1; y++)
        {
            var source = patch.Slice(((y - top) * patchWidth) + (x0 - left), x1 - x0);
            var target = canvas.Slice((y * Width) + x0, x1 - x0);
            for (var x = 0; x < source.Length; x++)
            {
                var pixel = source[x];
                if (pixel >> 24 != 0)
                {
                    target[x] = pixel;
                }
            }
        }
    }

    private void ClearRect(int left, int top, int width, int height)
    {
        var (x0, y0) = (Math.Max(0, left), Math.Max(0, top));
        var (x1, y1) = (Math.Min(Width, left + width), Math.Min(Height, top + height));
        for (var y = y0; y < y1 && x1 > x0; y++)
        {
            Array.Clear(Canvas, ((y * Width) + x0) * 4, (x1 - x0) * 4);
        }
    }

    private sealed record FrameInfo(int Left, int Top, int Width, int Height, TimeSpan Delay, int Disposal);
}
