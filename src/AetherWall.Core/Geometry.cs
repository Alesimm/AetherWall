namespace AetherWall.Core;

public readonly record struct RectI(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>True when <paramref name="inner"/> lies completely inside this rectangle.</summary>
    public bool Contains(RectI inner) =>
        inner.Left >= Left && inner.Top >= Top && inner.Right <= Right && inner.Bottom <= Bottom;
}

public readonly record struct CoverLayout(int ScaledWidth, int ScaledHeight, int OffsetX, int OffsetY);

public static class Layout
{
    /// <summary>
    /// "Fill" scaling: the source is scaled uniformly until it covers the whole target, then cropped around the centre.
    /// Offset is the top-left of the crop window inside the scaled source.
    /// </summary>
    public static CoverLayout Cover(int sourceWidth, int sourceHeight, int targetWidth, int targetHeight)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0 || targetWidth <= 0 || targetHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceWidth), "All dimensions must be positive.");
        }

        var scale = Math.Max((double)targetWidth / sourceWidth, (double)targetHeight / sourceHeight);
        var scaledWidth = Math.Max(targetWidth, (int)Math.Round(sourceWidth * scale));
        var scaledHeight = Math.Max(targetHeight, (int)Math.Round(sourceHeight * scale));
        return new CoverLayout(scaledWidth, scaledHeight, (scaledWidth - targetWidth) / 2, (scaledHeight - targetHeight) / 2);
    }
}
