namespace AetherWall.Core;

/// <summary>
/// Pure-C# box-averaging downscaler for premultiplied BGRA frames.
/// Prevents 4K/8K animated GIFs and WebPs from overflowing the GPU frame cache or exceeding
/// D3D11 texture limits by scaling frames down to the monitor's target size before upload.
/// </summary>
public static class BgraResampler
{
    public const int MaxGpuTextureDimension = 16384;

    /// <summary>
    /// Returns the dimensions an animated image frame should be uploaded at.
    /// Never upscales smaller animations; only downscales when the source exceeds the monitor
    /// (and respects <see cref="FitMode.Center"/> unless exceeding GPU texture limits).
    /// </summary>
    public static (int Width, int Height) ComputeAnimatedTargetSize(int sourceWidth, int sourceHeight, int monitorWidth, int monitorHeight, FitMode fit)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0 || monitorWidth <= 0 || monitorHeight <= 0)
        {
            return (sourceWidth, sourceHeight);
        }

        if (fit != FitMode.Center && (sourceWidth > monitorWidth || sourceHeight > monitorHeight))
        {
            var place = Layout.Place(sourceWidth, sourceHeight, monitorWidth, monitorHeight, fit);
            if (place.ScaledWidth <= sourceWidth && place.ScaledHeight <= sourceHeight
                && (place.ScaledWidth < sourceWidth || place.ScaledHeight < sourceHeight))
            {
                return ClampToGpuLimit(place.ScaledWidth, place.ScaledHeight);
            }
        }

        return ClampToGpuLimit(sourceWidth, sourceHeight);
    }

    private static (int Width, int Height) ClampToGpuLimit(int width, int height)
    {
        if (width <= MaxGpuTextureDimension && height <= MaxGpuTextureDimension)
        {
            return (width, height);
        }

        var scale = Math.Min((double)MaxGpuTextureDimension / width, (double)MaxGpuTextureDimension / height);
        return (Math.Max(1, (int)Math.Floor(width * scale)), Math.Max(1, (int)Math.Floor(height * scale)));
    }

    /// <summary>
    /// Downscales premultiplied BGRA pixels from <paramref name="sourceWidth"/>x<paramref name="sourceHeight"/>
    /// into <paramref name="destination"/> (<paramref name="destWidth"/>x<paramref name="destHeight"/>) using
    /// area/box averaging (anti-aliased, zero extra allocations).
    /// </summary>
    public static void Downscale(byte[] source, int sourceWidth, int sourceHeight, byte[] destination, int destWidth, int destHeight)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(source.Length, sourceWidth * sourceHeight * 4);
        ArgumentOutOfRangeException.ThrowIfLessThan(destination.Length, destWidth * destHeight * 4);

        if (sourceWidth == destWidth && sourceHeight == destHeight)
        {
            Buffer.BlockCopy(source, 0, destination, 0, destWidth * destHeight * 4);
            return;
        }

        var scaleX = (double)sourceWidth / destWidth;
        var scaleY = (double)sourceHeight / destHeight;

        for (var dy = 0; dy < destHeight; dy++)
        {
            var sy0 = (int)Math.Floor(dy * scaleY);
            var sy1 = Math.Min(sourceHeight, Math.Max(sy0 + 1, (int)Math.Ceiling((dy + 1) * scaleY)));
            var rowDest = dy * destWidth * 4;

            for (var dx = 0; dx < destWidth; dx++)
            {
                var sx0 = (int)Math.Floor(dx * scaleX);
                var sx1 = Math.Min(sourceWidth, Math.Max(sx0 + 1, (int)Math.Ceiling((dx + 1) * scaleX)));

                var sumB = 0;
                var sumG = 0;
                var sumR = 0;
                var sumA = 0;
                var count = 0;

                for (var sy = sy0; sy < sy1; sy++)
                {
                    var idx = ((sy * sourceWidth) + sx0) * 4;
                    for (var sx = sx0; sx < sx1; sx++, idx += 4)
                    {
                        sumB += source[idx];
                        sumG += source[idx + 1];
                        sumR += source[idx + 2];
                        sumA += source[idx + 3];
                        count++;
                    }
                }

                var dIdx = rowDest + (dx * 4);
                var half = count >> 1;
                destination[dIdx] = (byte)((sumB + half) / count);
                destination[dIdx + 1] = (byte)((sumG + half) / count);
                destination[dIdx + 2] = (byte)((sumR + half) / count);
                destination[dIdx + 3] = (byte)((sumA + half) / count);
            }
        }
    }
}
