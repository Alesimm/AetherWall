using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using AetherWall.Core;

namespace AetherWall.Engine;

/// <summary>
/// Generates and caches PNG video thumbnails via bundled libmpv when Windows Explorer's shell
/// thumbnailer lacks the video codec (e.g. HEVC/H.265, AV1, 10-bit H.264, MKV).
/// </summary>
public static class VideoThumbnailer
{
    public const int DefaultWidth = 528;
    public const int DefaultHeight = 297;

    // Limit concurrent software decodes so opening a large library never spikes CPU/RAM.
    private static readonly SemaphoreSlim Gate = new(2, 2);
    private static readonly uint[] CrcTable = BuildCrcTable();

    /// <summary>
    /// Returns the path to a cached PNG thumbnail for <paramref name="videoPath"/> (local file or HTTPS URL),
    /// generating it with libmpv if needed. Returns <c>null</c> if libmpv is unavailable or decoding fails.
    /// </summary>
    public static async Task<string?> GetOrCreateAsync(
        string videoPath,
        string? cacheDir = null,
        int width = DefaultWidth,
        int height = DefaultHeight,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(videoPath))
        {
            return null;
        }

        var trimmed = videoPath.Trim();
        var isRemote = IsRemoteUrl(trimmed);
        if ((!isRemote && !File.Exists(trimmed)) || !MpvVideoPlayer.IsAvailable)
        {
            return null;
        }

        var dir = cacheDir ?? AppPaths.ThumbnailsDir;
        var cachePath = GetCachePath(trimmed, dir);
        if (cachePath is null)
        {
            return null;
        }

        if (File.Exists(cachePath))
        {
            return cachePath;
        }

        await Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (File.Exists(cachePath))
            {
                return cachePath;
            }

            var timeoutMs = isRemote ? 8000 : 4500;
            var captured = await Task.Run(
                () => MpvVideoPlayer.CaptureFrameBgra(trimmed, width, height, out var bgra, timeoutMs) ? bgra : null,
                ct).ConfigureAwait(false);
            if (captured is null)
            {
                return null;
            }

            Directory.CreateDirectory(dir);
            var temp = cachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                WriteRgbPngFromBgra(temp, captured, width, height);
                File.Move(temp, cachePath, overwrite: true);
                return cachePath;
            }
            finally
            {
                if (File.Exists(temp))
                {
                    try
                    {
                        File.Delete(temp);
                    }
                    catch (IOException)
                    {
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Thumbnail cache write failed for '{Path.GetFileName(videoPath)}': {ex.Message}");
            return null;
        }
        finally
        {
            Gate.Release();
        }
    }

    private static bool IsRemoteUrl(string path)
    {
        var trimmed = path.AsSpan().Trim();
        return trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
    }

    internal static string? GetCachePath(string videoPath, string cacheDir)
    {
        try
        {
            var trimmed = videoPath.Trim();
            string key;
            if (IsRemoteUrl(trimmed))
            {
                key = "REMOTE|" + trimmed;
            }
            else
            {
                var info = new FileInfo(trimmed);
                if (!info.Exists)
                {
                    return null;
                }

                key = $"{Path.GetFullPath(trimmed).ToUpperInvariant()}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
            }

            var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
            return Path.Combine(cacheDir, hash[..24] + ".png");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Minimal, zero-dependency, NativeAOT-safe PNG encoder (RGB24, color type 2) from a BGRA buffer.</summary>
    internal static void WriteRgbPngFromBgra(string path, ReadOnlySpan<byte> bgra, int width, int height)
    {
        var raw = new byte[height * (1 + (width * 3))];
        for (var y = 0; y < height; y++)
        {
            var dstRow = y * (1 + (width * 3));
            raw[dstRow] = 0; // filter type None
            var srcRow = y * width * 4;
            for (var x = 0; x < width; x++)
            {
                var s = srcRow + (x * 4);
                var d = dstRow + 1 + (x * 3);
                raw[d] = bgra[s + 2];     // R
                raw[d + 1] = bgra[s + 1]; // G
                raw[d + 2] = bgra[s];     // B
            }
        }

        byte[] idat;
        using (var ms = new MemoryStream())
        {
            using (var zlib = new ZLibStream(ms, CompressionLevel.Fastest, leaveOpen: true))
            {
                zlib.Write(raw, 0, raw.Length);
            }

            idat = ms.ToArray();
        }

        using var fs = File.Create(path);
        fs.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[0..4], width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 2; // RGB
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WriteChunk(fs, "IHDR"u8, ihdr);
        WriteChunk(fs, "IDAT"u8, idat);
        WriteChunk(fs, "IEND"u8, ReadOnlySpan<byte>.Empty);
    }

    private static void WriteChunk(Stream stream, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> lenBuf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(lenBuf, data.Length);
        stream.Write(lenBuf);
        stream.Write(type);
        if (!data.IsEmpty)
        {
            stream.Write(data);
        }

        var crc = ComputeCrc32(type, data);
        BinaryPrimitives.WriteUInt32BigEndian(lenBuf, crc);
        stream.Write(lenBuf);
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in type)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        foreach (var b in data)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return crc ^ 0xFFFFFFFFu;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }
}
