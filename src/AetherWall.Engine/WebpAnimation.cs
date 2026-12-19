using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace AetherWall.Engine;

/// <summary>Common contract for frame-by-frame animated image decoders (GIF and animated WebP).</summary>
internal interface IAnimatedFrames
{
    int Width { get; }
    int Height { get; }
    int FrameCount { get; }
    int NextIndex { get; }
    byte[] Canvas { get; }
    Task<TimeSpan> RenderNextAsync();
}

/// <summary>
/// Animated WebP demuxer + compositor.
/// Windows' built-in WIC WebP codec decodes single-frame VP8/VP8L/ALPH bitstreams natively,
/// but exposes only the first frame of an animated container. This class parses the RIFF WEBP
/// VP8X/ANIM/ANMF chunks in pure C# and wraps each frame payload as a standalone single-frame
/// WebP for WIC to decode, then composites frames onto <see cref="Canvas"/> with alpha blending
/// and disposal rules. Zero external dependencies, 100% NativeAOT-compatible.
/// </summary>
internal sealed class WebpAnimatedImage : IAnimatedFrames
{
    private readonly List<WebpFrame> _frames;
    private byte[] _patch = [];
    private int _next;

    private WebpAnimatedImage(int width, int height, List<WebpFrame> frames)
    {
        Width = width;
        Height = height;
        _frames = frames;
        Canvas = new byte[width * height * 4];
    }

    public int Width { get; }

    public int Height { get; }

    public int FrameCount => _frames.Count;

    public int NextIndex => _next;

    public byte[] Canvas { get; }

    /// <summary>
    /// Parses a WebP byte stream. Returns null if the file is not an animated WebP (fewer than 2 frames).
    /// </summary>
    public static WebpAnimatedImage? TryParse(byte[] data)
    {
        if (data.Length < 12
            || !IsTag(data, 0, "RIFF"u8)
            || !IsTag(data, 8, "WEBP"u8))
        {
            return null;
        }

        int canvasWidth = 0, canvasHeight = 0;
        var hasAnimationFlag = false;
        var frames = new List<WebpFrame>();

        var pos = 12;
        while (pos + 8 <= data.Length)
        {
            var chunkSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos + 4, 4));
            var payloadStart = pos + 8;
            if (chunkSize < 0 || payloadStart + chunkSize > data.Length)
            {
                break;
            }

            if (IsTag(data, pos, "VP8X"u8) && chunkSize >= 10)
            {
                var flags = data[payloadStart];
                hasAnimationFlag = (flags & 0x02) != 0;
                canvasWidth = ReadUInt24(data, payloadStart + 4) + 1;
                canvasHeight = ReadUInt24(data, payloadStart + 7) + 1;
            }
            else if (IsTag(data, pos, "ANMF"u8) && chunkSize > 16)
            {
                var x = ReadUInt24(data, payloadStart) * 2;
                var y = ReadUInt24(data, payloadStart + 3) * 2;
                var w = ReadUInt24(data, payloadStart + 6) + 1;
                var h = ReadUInt24(data, payloadStart + 9) + 1;
                var durationMs = ReadUInt24(data, payloadStart + 12);
                var frameFlags = data[payloadStart + 15];
                var disposeToBackground = (frameFlags & 0x01) != 0;
                var noBlend = (frameFlags & 0x02) != 0;

                var bitstream = BuildStandaloneWebp(data.AsSpan(payloadStart + 16, chunkSize - 16), w, h);
                var delay = durationMs <= 0
                    ? TimeSpan.FromMilliseconds(100)
                    : TimeSpan.FromMilliseconds(Math.Max(10, durationMs));
                frames.Add(new WebpFrame(x, y, w, h, delay, disposeToBackground, noBlend, bitstream));
            }

            pos = payloadStart + chunkSize + (chunkSize & 1);
        }

        if (!hasAnimationFlag || canvasWidth <= 0 || canvasHeight <= 0 || frames.Count < 2)
        {
            return null;
        }

        return new WebpAnimatedImage(canvasWidth, canvasHeight, frames);
    }

    public static async Task<WebpAnimatedImage?> TryOpenAsync(string path, CancellationToken ct)
    {
        if (!Path.GetExtension(path).Equals(".webp", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // Quick header check before reading the whole file into memory.
        var header = new byte[32];
        await using (var probe = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        {
            var read = await probe.ReadAsync(header, ct).ConfigureAwait(false);
            if (read < 22 || !IsTag(header, 0, "RIFF"u8) || !IsTag(header, 8, "WEBP"u8)
                || !IsTag(header, 12, "VP8X"u8) || (header[20] & 0x02) == 0)
            {
                return null;
            }
        }

        var data = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
        return TryParse(data);
    }

    public async Task<TimeSpan> RenderNextAsync()
    {
        var index = _next;
        _next = (_next + 1) % _frames.Count;
        var frame = _frames[index];

        if (index == 0)
        {
            Array.Clear(Canvas);
        }
        else if (_frames[index - 1] is { DisposeToBackground: true } prev)
        {
            ClearRect(prev.Left, prev.Top, prev.Width, prev.Height);
        }

        using var mem = new InMemoryRandomAccessStream();
        await mem.WriteAsync(frame.StandaloneWebp.AsBuffer());
        mem.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(mem);
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);

        var needed = bitmap.PixelWidth * bitmap.PixelHeight * 4;
        if (_patch.Length < needed)
        {
            _patch = new byte[needed];
        }

        bitmap.CopyToBuffer(_patch.AsBuffer(0, needed, needed));
        CompositePatch(frame.Left, frame.Top, bitmap.PixelWidth, bitmap.PixelHeight, frame.NoBlend);
        return frame.Delay;
    }

    /// <summary>Wraps an ANMF frame's sub-chunks (optional ALPH + VP8/VP8L) in a valid single-frame RIFF WEBP container.</summary>
    private static byte[] BuildStandaloneWebp(ReadOnlySpan<byte> payload, int width, int height)
    {
        var hasAlph = payload.Length >= 4 && IsTag(payload, 0, "ALPH"u8);
        var vp8xLen = hasAlph ? 18 : 0; // 8-byte header + 10-byte VP8X body
        var riffPayloadSize = 4 + vp8xLen + payload.Length; // "WEBP" + optional VP8X + sub-chunks
        var result = new byte[8 + riffPayloadSize];

        "RIFF"u8.CopyTo(result.AsSpan(0, 4));
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4, 4), (uint)riffPayloadSize);
        "WEBP"u8.CopyTo(result.AsSpan(8, 4));

        var offset = 12;
        if (hasAlph)
        {
            "VP8X"u8.CopyTo(result.AsSpan(offset, 4));
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(offset + 4, 4), 10u);
            result[offset + 8] = 0x10; // alpha flag
            WriteUInt24(result, offset + 12, width - 1);
            WriteUInt24(result, offset + 15, height - 1);
            offset += 18;
        }

        payload.CopyTo(result.AsSpan(offset));
        return result;
    }

    private void CompositePatch(int left, int top, int patchWidth, int patchHeight, bool overwrite)
    {
        var (x0, y0) = (Math.Max(0, left), Math.Max(0, top));
        var (x1, y1) = (Math.Min(Width, left + patchWidth), Math.Min(Height, top + patchHeight));
        if (x1 <= x0 || y1 <= y0)
        {
            return;
        }

        if (overwrite)
        {
            var rowBytes = (x1 - x0) * 4;
            for (var y = y0; y < y1; y++)
            {
                var srcOffset = (((y - top) * patchWidth) + (x0 - left)) * 4;
                var dstOffset = ((y * Width) + x0) * 4;
                System.Buffer.BlockCopy(_patch, srcOffset, Canvas, dstOffset, rowBytes);
            }

            return;
        }

        // Premultiplied alpha-over blending: out = src + dst * (1 - srcA/255).
        for (var y = y0; y < y1; y++)
        {
            var srcIdx = (((y - top) * patchWidth) + (x0 - left)) * 4;
            var dstIdx = ((y * Width) + x0) * 4;
            for (var x = x0; x < x1; x++, srcIdx += 4, dstIdx += 4)
            {
                var sa = _patch[srcIdx + 3];
                if (sa == 0)
                {
                    continue;
                }

                if (sa == 255)
                {
                    Canvas[dstIdx] = _patch[srcIdx];
                    Canvas[dstIdx + 1] = _patch[srcIdx + 1];
                    Canvas[dstIdx + 2] = _patch[srcIdx + 2];
                    Canvas[dstIdx + 3] = 255;
                }
                else
                {
                    var inv = 255 - sa;
                    Canvas[dstIdx] = (byte)Math.Min(255, _patch[srcIdx] + ((Canvas[dstIdx] * inv + 127) / 255));
                    Canvas[dstIdx + 1] = (byte)Math.Min(255, _patch[srcIdx + 1] + ((Canvas[dstIdx + 1] * inv + 127) / 255));
                    Canvas[dstIdx + 2] = (byte)Math.Min(255, _patch[srcIdx + 2] + ((Canvas[dstIdx + 2] * inv + 127) / 255));
                    Canvas[dstIdx + 3] = (byte)Math.Min(255, sa + ((Canvas[dstIdx + 3] * inv + 127) / 255));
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

    private static bool IsTag(ReadOnlySpan<byte> data, int offset, ReadOnlySpan<byte> tag) =>
        offset + 4 <= data.Length && data.Slice(offset, 4).SequenceEqual(tag);

    private static int ReadUInt24(ReadOnlySpan<byte> data, int offset) =>
        data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16);

    private static void WriteUInt24(byte[] data, int offset, int value)
    {
        data[offset] = (byte)(value & 0xFF);
        data[offset + 1] = (byte)((value >> 8) & 0xFF);
        data[offset + 2] = (byte)((value >> 16) & 0xFF);
    }

    private sealed record WebpFrame(
        int Left,
        int Top,
        int Width,
        int Height,
        TimeSpan Delay,
        bool DisposeToBackground,
        bool NoBlend,
        byte[] StandaloneWebp);
}
