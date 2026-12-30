using AetherWall.Core;

namespace AetherWall.Engine;

/// <summary>Miniaturas de shaders: Windows no sabe dibujarlas, así que las dibuja Direct3D y se guardan en caché.</summary>
public static class ShaderThumbnailer
{
    public const int Width = 528;
    public const int Height = 300;

    // De una en una: al abrir Descubrir se piden todas a la vez y cada una crea su dispositivo Direct3D.
    private static readonly Lock Gate = new();

    public static string? GetOrCreate(string shaderPath, string? cacheDirectory = null)
    {
        try
        {
            var cache = VideoThumbnailer.GetCachePath(shaderPath, cacheDirectory ?? AppPaths.ThumbnailsDir);
            if (cache is null || File.Exists(cache))
            {
                return cache;
            }

            lock (Gate)
            {
                if (File.Exists(cache))
                {
                    return cache;
                }

                if (ShaderRenderer.RenderStill(File.ReadAllText(shaderPath), Width, Height, 12f) is not { } pixels)
                {
                    return null;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
                var temp = cache + "." + Guid.NewGuid().ToString("N") + ".tmp";
                VideoThumbnailer.WriteRgbPngFromBgra(temp, pixels, Width, Height);
                File.Move(temp, cache, overwrite: true);
                return cache;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Cannot save a shader thumbnail: {ex.Message}");
            return null;
        }
    }
}
