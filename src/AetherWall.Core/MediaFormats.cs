namespace AetherWall.Core;

/// <summary>File types the prototype accepts. Actual decoding depends on the codecs installed in Windows.</summary>
public static class MediaFormats
{
    public static IReadOnlyList<string> ImageExtensions { get; } =
        [".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp", ".avif", ".heic", ".tif", ".tiff"];

    public static IReadOnlyList<string> VideoExtensions { get; } =
        [".mp4", ".m4v", ".mov", ".mkv", ".webm", ".avi", ".wmv", ".mpeg", ".mpg", ".ts", ".m2ts", ".ogv", ".3gp"];

    public static IReadOnlyList<string> WebExtensions { get; } =
        [".awp", ".html", ".htm"];

    public static IReadOnlyList<string> ShaderExtensions { get; } =
        [".hlsl"];

    public static IEnumerable<string> AllExtensions =>
        ImageExtensions.Concat(VideoExtensions).Concat(WebExtensions).Concat(ShaderExtensions);

    /// <summary>Image containers that can hold an animation. Whether a given file is animated is only known after opening it.</summary>
    public static bool MayBeAnimated(string path) =>
        Path.GetExtension(path) is { } ext
        && (ext.Equals(".gif", StringComparison.OrdinalIgnoreCase) || ext.Equals(".webp", StringComparison.OrdinalIgnoreCase));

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

        if (WebExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
        {
            kind = WallpaperKind.Web;
            return true;
        }

        if (ShaderExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
        {
            kind = WallpaperKind.Shader;
            return true;
        }

        kind = default;
        return false;
    }
}
