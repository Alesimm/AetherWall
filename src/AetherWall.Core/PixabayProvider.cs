using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AetherWall.Core;

/// <summary>
/// Vídeos de Pixabay mediante su API oficial y gratuita. Cada usuario pone su propia clave.
/// La API exige guardar las respuestas 24 horas y mostrar de dónde vienen los resultados.
/// </summary>
public sealed class PixabayProvider(HttpClient http, Func<string?> apiKey, string? cacheDirectory = null) : IContentProvider
{
    private const string Endpoint = "https://pixabay.com/api/videos/";
    private const int MaxWidth = 2560;
    private static readonly TimeSpan CacheTime = TimeSpan.FromHours(24);
    private static readonly string[] Renditions = ["large", "medium", "small", "tiny"];

    private readonly string _cacheDirectory = cacheDirectory ?? AppPaths.SearchCacheDir;

    public string Id => "pixabay";
    public string DisplayName => "Pixabay";
    public bool SupportsVideos => true;

    public async Task<ContentSearchResult> SearchAsync(ContentSearchQuery query, CancellationToken ct = default)
    {
        var key = apiKey()?.Trim();
        if (string.IsNullOrEmpty(key) || query.Filter == ContentMediaFilter.Images)
        {
            return new ContentSearchResult(Id, []);
        }

        var parameters = BuildParameters(query);
        try
        {
            if (ReadCache(parameters) is { } cached)
            {
                return new ContentSearchResult(Id, cached);
            }

            using var response = await http.GetAsync($"{Endpoint}?key={Uri.EscapeDataString(key)}&{parameters}", ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new ContentSearchResult(Id, [], response.StatusCode switch
                {
                    HttpStatusCode.TooManyRequests => "Pixabay: demasiadas búsquedas seguidas. Espera un minuto.",
                    // Pedir una página que no existe también devuelve 400.
                    HttpStatusCode.BadRequest when query.Page > 1 => null,
                    HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                        "Pixabay no aceptó la clave. Revísala en Configuración.",
                    _ => $"Pixabay respondió {(int)response.StatusCode}.",
                });
            }

            var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var parsed = Parse(json);
            WriteCache(parameters, json);
            return new ContentSearchResult(Id, parsed);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return new ContentSearchResult(Id, [], "Pixabay tardó demasiado en responder.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or InvalidOperationException)
        {
            return new ContentSearchResult(Id, [], "Pixabay no está disponible ahora.");
        }
    }

    internal static string BuildParameters(ContentSearchQuery query)
    {
        var typed = query.Query.Trim();
        var term = DiscoverTerms.ToEnglish(typed);
        if (term.Length > 100)
        {
            term = term[..100];
        }

        // Lo que no se pudo traducir se busca en español.
        var english = !string.Equals(typed, term, StringComparison.OrdinalIgnoreCase) || DiscoverTerms.IsEnglish(term);
        var size = Math.Clamp(query.PageSize, 3, 200);
        var parameters = $"safesearch=true&min_width=1920&order=popular&per_page={size}&page={Math.Max(1, query.Page)}";
        if (term.Length == 0)
        {
            return parameters + "&category=backgrounds";
        }

        parameters += $"&q={Uri.EscapeDataString(term)}&lang={(english ? "en" : "es")}";
        return term.Equals("anime", StringComparison.OrdinalIgnoreCase) ? parameters + "&video_type=animation" : parameters;
    }

    private static List<RemoteWallpaper> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var items = new List<RemoteWallpaper>();
        if (!document.RootElement.TryGetProperty("hits", out var hits) || hits.ValueKind != JsonValueKind.Array)
        {
            return items;
        }

        foreach (var hit in hits.EnumerateArray())
        {
            if (!hit.TryGetProperty("id", out var id) || !hit.TryGetProperty("videos", out var videos)
                || PickRendition(videos) is not { } video)
            {
                continue;
            }

            var tags = Text(hit, "tags") ?? string.Empty;
            var title = string.Join(" · ", tags.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Take(3));
            items.Add(new RemoteWallpaper(
                Id: id.ToString(),
                ProviderId: "pixabay",
                Title: title.Length == 0 ? $"Vídeo {id}" : char.ToUpperInvariant(title[0]) + title[1..],
                Kind: WallpaperKind.Video,
                IsAnimated: true,
                DownloadUrl: video.Url,
                ThumbnailUrl: video.Thumbnail,
                PageUrl: Text(hit, "pageURL"),
                Width: video.Width,
                Height: video.Height,
                Author: Text(hit, "user") ?? "Pixabay",
                License: "Pixabay Content License",
                LicenseUrl: "https://pixabay.com/service/license-summary/",
                FileExtension: ".mp4"));
        }

        return items;
    }

    /// <summary>La versión más grande que no pase de 2560 px: un 4K gasta mucho más y apenas se nota.</summary>
    private static (string Url, string? Thumbnail, int Width, int Height)? PickRendition(JsonElement videos)
    {
        foreach (var name in Renditions)
        {
            if (videos.TryGetProperty(name, out var video)
                && Text(video, "url") is { Length: > 0 } url
                && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
                && Number(video, "width") is > 0 and <= MaxWidth)
            {
                return (url, Text(video, "thumbnail") is { Length: > 0 } t ? t : null, Number(video, "width"), Number(video, "height"));
            }
        }

        return null;
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : 0;

    // La clave nunca forma parte del nombre ni del contenido de la caché.
    private string CachePath(string parameters) =>
        Path.Combine(_cacheDirectory, "pixabay-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(parameters)))[..32] + ".json");

    /// <summary>La respuesta guardada, o null si no hay, caducó o el archivo está dañado (entonces se vuelve a pedir).</summary>
    private List<RemoteWallpaper>? ReadCache(string parameters)
    {
        try
        {
            var file = new FileInfo(CachePath(parameters));
            return file.Exists && DateTime.UtcNow - file.LastWriteTimeUtc < CacheTime ? Parse(File.ReadAllText(file.FullName)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private void WriteCache(string parameters, string json)
    {
        try
        {
            Directory.CreateDirectory(_cacheDirectory);
            foreach (var old in Directory.EnumerateFiles(_cacheDirectory, "pixabay-*.json"))
            {
                if (DateTime.UtcNow - File.GetLastWriteTimeUtc(old) >= CacheTime)
                {
                    File.Delete(old);
                }
            }

            File.WriteAllText(CachePath(parameters), json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Sin caché la búsqueda sigue funcionando.
        }
    }
}
