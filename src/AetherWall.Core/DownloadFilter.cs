namespace AetherWall.Core;

/// <summary>Qué archivos nuevos de Descargas merecen un aviso.</summary>
public static class DownloadFilter
{
    /// <summary>Una imagen fija más pequeña que esto suele ser un icono o una captura, no un fondo.</summary>
    public const long MinStillImageBytes = 200 * 1024;

    public const long MaxStillImageBytes = 60L * 1024 * 1024;

    public static bool IsCandidate(string path, long bytes) =>
        bytes > 0
        && MediaFormats.TryGetKind(path, out var kind)
        && (kind != WallpaperKind.Image || MediaFormats.MayBeAnimated(path)
            || (bytes >= MinStillImageBytes && bytes <= MaxStillImageBytes));
}
