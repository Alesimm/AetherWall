namespace AetherWall.Core;

/// <summary>File types the prototype accepts. Actual decoding depends on the codecs installed in Windows.</summary>
public static class MediaFormats
{
    public static IReadOnlyList<string> ImageExtensions { get; } =
        [".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp", ".avif", ".heic", ".tif", ".tiff"];

    public static IReadOnlyList<string> VideoExtensions { get; } =
        [".mp4", ".m4v", ".mov", ".mkv", ".webm", ".avi", ".wmv"];

    public static IEnumerable<string> AllExtensions => ImageExtensions.Concat(VideoExtensions);

    public static bool TryGetKind(string path, out WallpaperKind kind)
    {
        var ext = Path.GetExtension(path);
        if (ImageExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
        {
            kind = WallpaperKind.Image;
            return true;
        }

        if (VideoExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
        {
            kind = WallpaperKind.Video;
            return true;
        }

        kind = default;
        return false;
    }
}
