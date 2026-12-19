namespace AetherWall.Core;

public readonly record struct RectI(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public bool IsEmpty => Width <= 0 || Height <= 0;
    public long Area => IsEmpty ? 0 : (long)Width * Height;

    /// <summary>True when <paramref name="inner"/> lies completely inside this rectangle.</summary>
    public bool Contains(RectI inner) =>
        inner.Left >= Left && inner.Top >= Top && inner.Right <= Right && inner.Bottom <= Bottom;

    /// <summary>The part shared with <paramref name="other"/>; empty when they do not overlap.</summary>
    public RectI Intersect(RectI other) =>
        new(Math.Max(Left, other.Left), Math.Max(Top, other.Top), Math.Min(Right, other.Right), Math.Min(Bottom, other.Bottom));
}

public readonly record struct CoverLayout(int ScaledWidth, int ScaledHeight, int OffsetX, int OffsetY);

/// <summary>
/// Where a source ends up on a target. The source is first scaled to ScaledWidth x ScaledHeight; then the
/// <see cref="Source"/> part of that scaled picture is drawn onto the <see cref="Dest"/> part of the target.
/// Both rectangles always have the same size, so nothing is scaled twice.
/// </summary>
public readonly record struct Placement(int ScaledWidth, int ScaledHeight, RectI Source, RectI Dest)
{
    /// <summary>True when the picture covers the whole target (no bars around it).</summary>
    public bool CoversTarget(int targetWidth, int targetHeight) =>
        Dest.Left == 0 && Dest.Top == 0 && Dest.Width == targetWidth && Dest.Height == targetHeight;
}

public static class Layout
{
    /// <summary>
    /// "Fill" scaling: the source is scaled uniformly until it covers the whole target, then cropped around the centre.
    /// Offset is the top-left of the crop window inside the scaled source.
    /// </summary>
    public static CoverLayout Cover(int sourceWidth, int sourceHeight, int targetWidth, int targetHeight)
    {
        RequirePositive(sourceWidth, sourceHeight, targetWidth, targetHeight);
        var scale = Math.Max((double)targetWidth / sourceWidth, (double)targetHeight / sourceHeight);
        var scaledWidth = Math.Max(targetWidth, (int)Math.Round(sourceWidth * scale));
        var scaledHeight = Math.Max(targetHeight, (int)Math.Round(sourceHeight * scale));
        return new CoverLayout(scaledWidth, scaledHeight, (scaledWidth - targetWidth) / 2, (scaledHeight - targetHeight) / 2);
    }

    /// <summary>Places a source on a target according to <paramref name="mode"/>, always centred.</summary>
    public static Placement Place(int sourceWidth, int sourceHeight, int targetWidth, int targetHeight, FitMode mode)
    {
        RequirePositive(sourceWidth, sourceHeight, targetWidth, targetHeight);
        int scaledWidth, scaledHeight;
        switch (mode)
        {
            case FitMode.Fit:
                var fit = Math.Min((double)targetWidth / sourceWidth, (double)targetHeight / sourceHeight);
                scaledWidth = Math.Clamp((int)Math.Round(sourceWidth * fit), 1, targetWidth);
                scaledHeight = Math.Clamp((int)Math.Round(sourceHeight * fit), 1, targetHeight);
                break;
            case FitMode.Stretch:
                (scaledWidth, scaledHeight) = (targetWidth, targetHeight);
                break;
            case FitMode.Center:
                (scaledWidth, scaledHeight) = (sourceWidth, sourceHeight);
                break;
            default:
                var cover = Cover(sourceWidth, sourceHeight, targetWidth, targetHeight);
                (scaledWidth, scaledHeight) = (cover.ScaledWidth, cover.ScaledHeight);
                break;
        }

        // Per axis: what is larger than the target is cropped around the centre, what is smaller is centred on it.
        var (sourceX, destX, width) = CentreAxis(scaledWidth, targetWidth);
        var (sourceY, destY, height) = CentreAxis(scaledHeight, targetHeight);
        return new Placement(scaledWidth, scaledHeight,
            new RectI(sourceX, sourceY, sourceX + width, sourceY + height),
            new RectI(destX, destY, destX + width, destY + height));
    }

    private static (int SourceStart, int DestStart, int Length) CentreAxis(int scaled, int target) =>
        scaled >= target ? ((scaled - target) / 2, 0, target) : (0, (target - scaled) / 2, scaled);

    private static void RequirePositive(int sourceWidth, int sourceHeight, int targetWidth, int targetHeight)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0 || targetWidth <= 0 || targetHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceWidth), "All dimensions must be positive.");
        }
    }
}
