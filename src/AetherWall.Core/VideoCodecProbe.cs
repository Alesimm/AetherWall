using System.Buffers.Binary;
using System.Text;

namespace AetherWall.Core;

public sealed record VideoCodecInfo(string Name, bool LikelyRequiresExtension);

/// <summary>
/// Lightweight, AOT-safe container probe that reads the video codec FourCC/CodecID from MP4/MOV
/// (ISO BMFF) and MKV/WebM (EBML) headers so missing-codec errors can name the exact codec.
/// </summary>
public static class VideoCodecProbe
{
    public static VideoCodecInfo? Inspect(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Inspect(stream);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static VideoCodecInfo? Inspect(Stream stream)
    {
        if (stream.Length < 12)
        {
            return null;
        }

        Span<byte> head = stackalloc byte[12];
        stream.Position = 0;
        if (stream.Read(head) < 12)
        {
            return null;
        }

        if (head[4..8].SequenceEqual("ftyp"u8))
        {
            return InspectIsoBmff(stream, 0, stream.Length);
        }

        // EBML header magic: 0x1A 0x45 0xDF 0xA3
        if (head[0] == 0x1A && head[1] == 0x45 && head[2] == 0xDF && head[3] == 0xA3)
        {
            return InspectEbml(stream);
        }

        return null;
    }

    private static VideoCodecInfo? InspectIsoBmff(Stream stream, long start, long end)
    {
        Span<byte> header = stackalloc byte[16];
        var pos = start;
        while (pos + 8 <= end)
        {
            stream.Position = pos;
            if (stream.Read(header[..8]) < 8)
            {
                break;
            }

            var size32 = BinaryPrimitives.ReadUInt32BigEndian(header[..4]);
            long boxSize;
            var headerSize = 8;
            if (size32 == 1)
            {
                if (pos + 16 > end || stream.Read(header[8..16]) < 8)
                {
                    break;
                }

                boxSize = (long)BinaryPrimitives.ReadUInt64BigEndian(header[8..16]);
                headerSize = 16;
            }
            else if (size32 == 0)
            {
                boxSize = end - pos;
            }
            else
            {
                boxSize = size32;
            }

            if (boxSize < headerSize || pos + boxSize > end)
            {
                break;
            }

            var type = header[4..8];
            var childStart = pos + headerSize;
            var childEnd = pos + boxSize;

            if (type.SequenceEqual("moov"u8) || type.SequenceEqual("trak"u8)
                || type.SequenceEqual("mdia"u8) || type.SequenceEqual("minf"u8)
                || type.SequenceEqual("stbl"u8))
            {
                var found = InspectIsoBmff(stream, childStart, childEnd);
                if (found is not null)
                {
                    return found;
                }
            }
            else if (type.SequenceEqual("stsd"u8) && childStart + 16 <= childEnd)
            {
                // FullBox: 4 bytes version/flags + 4 bytes entry_count, followed by SampleEntry boxes
                var found = InspectSampleDescriptions(stream, childStart + 8, childEnd);
                if (found is not null)
                {
                    return found;
                }
            }

            pos = childEnd;
        }

        return null;
    }

    private static VideoCodecInfo? InspectSampleDescriptions(Stream stream, long start, long end)
    {
        Span<byte> entryHeader = stackalloc byte[8];
        var pos = start;
        while (pos + 8 <= end)
        {
            stream.Position = pos;
            if (stream.Read(entryHeader) < 8)
            {
                break;
            }

            var size = BinaryPrimitives.ReadUInt32BigEndian(entryHeader[..4]);
            if (size < 8 || pos + size > end)
            {
                break;
            }

            var fourCc = Encoding.ASCII.GetString(entryHeader[4..8]);
            var info = MapFourCc(fourCc);
            if (info is not null)
            {
                return info;
            }

            pos += size;
        }

        return null;
    }

    private static VideoCodecInfo? MapFourCc(string fourCc) => fourCc switch
    {
        "hvc1" or "hev1" or "dvh1" or "dvhe" => new("HEVC (H.265)", LikelyRequiresExtension: true),
        "avc1" or "avc3" => new("H.264 (AVC)", LikelyRequiresExtension: false),
        "av01" => new("AV1", LikelyRequiresExtension: true),
        "vp09" or "vp08" => new("VP9/VP8", LikelyRequiresExtension: true),
        "mp4v" => new("MPEG-4 Part 2", LikelyRequiresExtension: true),
        _ => null,
    };

    private static VideoCodecInfo? InspectEbml(Stream stream)
    {
        // Search the first 256 KB for EBML CodecID element (ID 0x86) starting with "V_".
        var limit = (int)Math.Min(stream.Length, 256 * 1024);
        var buf = new byte[limit];
        stream.Position = 0;
        var read = stream.Read(buf, 0, limit);
        if (read < 8)
        {
            return null;
        }

        for (var i = 0; i < read - 4; i++)
        {
            if (buf[i] == 0x86)
            {
                var lenByte = buf[i + 1];
                if ((lenByte & 0x80) == 0)
                {
                    continue;
                }

                var len = lenByte & 0x7F;
                if (len is >= 3 and <= 32 && i + 2 + len <= read && buf[i + 2] == (byte)'V' && buf[i + 3] == (byte)'_')
                {
                    var codecId = Encoding.ASCII.GetString(buf, i + 2, len);
                    return codecId switch
                    {
                        "V_MPEGH/ISO/HEVC" => new("HEVC (H.265)", LikelyRequiresExtension: true),
                        "V_MPEG4/ISO/AVC" => new("H.264 (AVC)", LikelyRequiresExtension: false),
                        "V_AV1" => new("AV1", LikelyRequiresExtension: true),
                        "V_VP9" => new("VP9", LikelyRequiresExtension: true),
                        "V_VP8" => new("VP8", LikelyRequiresExtension: true),
                        _ => new(codecId, LikelyRequiresExtension: true),
                    };
                }
            }
        }

        return null;
    }
}
