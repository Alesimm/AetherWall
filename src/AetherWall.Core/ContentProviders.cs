using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AetherWall.Core;

public enum ContentMediaFilter
{
    All,
    Images,
    Animated,
}

public sealed record ContentSearchQuery(
    string Query,
    ContentMediaFilter Filter = ContentMediaFilter.All,
    int Page = 1,
    int PageSize = 20);

/// <summary>One wallpaper result returned by a license-verified content provider (ADR-0009).</summary>
public sealed record RemoteWallpaper(
    string Id,
    string ProviderId,
    string Title,
    WallpaperKind Kind,
    bool IsAnimated,
    string DownloadUrl,
    string? ThumbnailUrl,
    string? PageUrl,
    int Width,
    int Height,
    string Author,
    string License,
    string? LicenseUrl,
    string FileExtension,
    string? AssetManifestUrl = null);

public sealed record ContentSearchResult(
    string ProviderId,
    IReadOnlyList<RemoteWallpaper> Items,
    string? Warning = null);

/// <summary>Saved next to every downloaded wallpaper for verifiable provenance and SPDX license tracking.</summary>
public sealed record WallpaperAttribution(
    string ProviderId,
    string RemoteId,
    string Title,
    string Author,
    string License,
    string? LicenseUrl,
    string? OriginalPageUrl,
    string SourceDownloadUrl,
    string Sha256,
    DateTimeOffset DownloadedUtc);

/// <summary>Contract for permitted online wallpaper sources (ADR-0009; Unsplash and Pexels are excluded).</summary>
public interface IContentProvider
{
    string Id { get; }
    string DisplayName { get; }
    bool SupportsVideos { get; }

    Task<ContentSearchResult> SearchAsync(ContentSearchQuery query, CancellationToken ct = default);

    /// <summary>Resolves lazy download URLs (for example NASA's collection.json video manifest).</summary>
    Task<string?> ResolveDownloadUrlAsync(RemoteWallpaper item, CancellationToken ct = default) =>
        Task.FromResult<string?>(item.DownloadUrl);
}

public static class ContentHttp
{
    public const string UserAgentProduct = "AetherWall";
    public const string UserAgentVersion = "0.4";

    public static HttpClient CreateClient(TimeSpan? timeout = null)
    {
        var client = new HttpClient { Timeout = timeout ?? TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue(UserAgentProduct, UserAgentVersion));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    public static string EnsureHttps(string url) =>
        url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            ? "https://" + url[7..]
            : url;
}

/// <summary>
/// Openverse API (Creative Commons / Public Domain images, no API key required).
/// Excludes mature content by default.
/// </summary>
public sealed class OpenverseProvider(HttpClient http) : IContentProvider
{
    private const string Endpoint = "https://api.openverse.org/v1/images/";

    public string Id => "openverse";
    public string DisplayName => "Openverse";
    public bool SupportsVideos => false;

    public async Task<ContentSearchResult> SearchAsync(ContentSearchQuery query, CancellationToken ct = default)
    {
        if (query.Filter == ContentMediaFilter.Animated || string.IsNullOrWhiteSpace(query.Query))
        {
            return new ContentSearchResult(Id, []);
        }

        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 50);
        var url = $"{Endpoint}?q={Uri.EscapeDataString(query.Query.Trim())}&page={page}&page_size={pageSize}&mature=false";

        try
        {
            using var resp = await http.GetAsync(url, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return new ContentSearchResult(Id, [], $"Openverse respondió {(int)resp.StatusCode}.");
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            return new ContentSearchResult(Id, ParseResults(doc.RootElement));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException)
        {
            return new ContentSearchResult(Id, [], $"Openverse no disponible: {ex.Message}");
        }
    }

    private static List<RemoteWallpaper> ParseResults(JsonElement root)
    {
        if (!root.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var items = new List<RemoteWallpaper>();
        foreach (var el in results.EnumerateArray())
        {
            if (el.TryGetProperty("mature", out var mature) && mature.ValueKind == JsonValueKind.True)
            {
                continue;
            }

            var downloadUrl = GetString(el, "url");
            if (string.IsNullOrWhiteSpace(downloadUrl))
            {
                continue;
            }

            var id = GetString(el, "id") ?? Guid.NewGuid().ToString("N");
            var title = GetString(el, "title") ?? "Sin título";
            var thumb = GetString(el, "thumbnail") ?? downloadUrl;
            var creator = GetString(el, "creator") ?? "Desconocido";
            var licenseRaw = GetString(el, "license") ?? "CC";
            var licenseVer = GetString(el, "license_version");
            var license = FormatOpenverseLicense(licenseRaw, licenseVer);
            var licenseUrl = GetString(el, "license_url");
            var pageUrl = GetString(el, "foreign_landing_url");
            var width = GetInt(el, "width");
            var height = GetInt(el, "height");
            var ext = InferExtension(downloadUrl, GetString(el, "filetype"), fallback: ".jpg");

            items.Add(new RemoteWallpaper(
                Id: id,
                ProviderId: "openverse",
                Title: title.Trim(),
                Kind: WallpaperKind.Image,
                IsAnimated: ext.Equals(".gif", StringComparison.OrdinalIgnoreCase),
                DownloadUrl: ContentHttp.EnsureHttps(downloadUrl),
                ThumbnailUrl: ContentHttp.EnsureHttps(thumb),
                PageUrl: pageUrl,
                Width: width,
                Height: height,
                Author: creator.Trim(),
                License: license,
                LicenseUrl: licenseUrl,
                FileExtension: ext));
        }

        return items;
    }

    private static string FormatOpenverseLicense(string license, string? version)
    {
        var upper = license.Trim().ToUpperInvariant();
        var spdx = upper switch
        {
            "CC0" => "CC0",
            "PDM" => "Public-Domain",
            _ => upper.StartsWith("CC-", StringComparison.Ordinal) ? upper : "CC-" + upper,
        };
        return string.IsNullOrWhiteSpace(version) ? spdx : $"{spdx}-{version.Trim()}";
    }

    private static string InferExtension(string url, string? fileType, string fallback)
    {
        if (!string.IsNullOrWhiteSpace(fileType))
        {
            var normalized = "." + fileType.Trim().TrimStart('.').ToLowerInvariant();
            if (MediaFormats.ImageExtensions.Contains(normalized, StringComparer.OrdinalIgnoreCase))
            {
                return normalized;
            }
        }

        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            var ext = Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
            if (MediaFormats.ImageExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
            {
                return ext;
            }
        }

        return fallback;
    }

    private static string? GetString(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int GetInt(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : 0;
}

/// <summary>
/// NASA Image and Video Library (Public Domain images and HD MP4 videos, no API key required).
/// Video URLs are resolved lazily from the item's collection.json manifest when downloading.
/// </summary>
public sealed class NasaMediaProvider(HttpClient http) : IContentProvider
{
    private const string Endpoint = "https://images-api.nasa.gov/search";

    public string Id => "nasa";
    public string DisplayName => "NASA";
    public bool SupportsVideos => true;

    public async Task<ContentSearchResult> SearchAsync(ContentSearchQuery query, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query.Query))
        {
            return new ContentSearchResult(Id, []);
        }

        var mediaType = query.Filter switch
        {
            ContentMediaFilter.Images => "image",
            ContentMediaFilter.Animated => "video",
            _ => "image,video",
        };
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 50);
        var url = $"{Endpoint}?q={Uri.EscapeDataString(query.Query.Trim())}&media_type={mediaType}&page={page}&page_size={pageSize}";

        try
        {
            using var resp = await http.GetAsync(url, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return new ContentSearchResult(Id, [], $"NASA respondió {(int)resp.StatusCode}.");
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            return new ContentSearchResult(Id, ParseResults(doc.RootElement));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException)
        {
            return new ContentSearchResult(Id, [], $"NASA no disponible: {ex.Message}");
        }
    }

    public async Task<string?> ResolveDownloadUrlAsync(RemoteWallpaper item, CancellationToken ct = default)
    {
        if (!string.IsNullOrEmpty(item.DownloadUrl) && !string.Equals(item.DownloadUrl, item.AssetManifestUrl, StringComparison.OrdinalIgnoreCase))
        {
            return ContentHttp.EnsureHttps(item.DownloadUrl);
        }

        if (string.IsNullOrEmpty(item.AssetManifestUrl))
        {
            return null;
        }

        using var resp = await http.GetAsync(ContentHttp.EnsureHttps(item.AssetManifestUrl), ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);

        return PickBestAssetUrl(doc.RootElement, item.Kind);
    }

    internal static string? PickBestAssetUrl(JsonElement manifestArray, WallpaperKind kind)
    {
        if (manifestArray.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var urls = new List<string>();
        foreach (var el in manifestArray.EnumerateArray())
        {
            if (el.ValueKind == JsonValueKind.String && el.GetString() is { Length: > 0 } u)
            {
                urls.Add(ContentHttp.EnsureHttps(u));
            }
        }

        string[] preferred = kind == WallpaperKind.Video
            ? ["~large.mp4", "~orig.mp4", "~medium.mp4", "~mobile.mp4", "~preview.mp4", ".mp4"]
            : ["~large.jpg", "~orig.jpg", "~orig.png", "~medium.jpg", ".jpg", ".png"];

        foreach (var suffix in preferred)
        {
            var match = urls.FirstOrDefault(u => u.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        return null;
    }

    private static List<RemoteWallpaper> ParseResults(JsonElement root)
    {
        if (!root.TryGetProperty("collection", out var col)
            || !col.TryGetProperty("items", out var itemsEl)
            || itemsEl.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var items = new List<RemoteWallpaper>();
        foreach (var el in itemsEl.EnumerateArray())
        {
            if (!el.TryGetProperty("data", out var dataArr) || dataArr.ValueKind != JsonValueKind.Array || dataArr.GetArrayLength() == 0)
            {
                continue;
            }

            var data = dataArr[0];
            var mediaType = data.TryGetProperty("media_type", out var mt) ? mt.GetString() : null;
            var isVideo = string.Equals(mediaType, "video", StringComparison.OrdinalIgnoreCase);
            if (!isVideo && !string.Equals(mediaType, "image", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var manifestUrl = el.TryGetProperty("href", out var hrefEl) ? hrefEl.GetString() : null;
            var nasaId = data.TryGetProperty("nasa_id", out var idEl) ? idEl.GetString() : null;
            var title = data.TryGetProperty("title", out var tEl) ? tEl.GetString() : nasaId;
            var author = (data.TryGetProperty("secondary_creator", out var sc) ? sc.GetString() : null)
                ?? (data.TryGetProperty("center", out var ctr) ? $"NASA ({ctr.GetString()})" : "NASA");

            string? previewUrl = null;
            string? mediumImgUrl = null;
            int width = 0, height = 0;
            if (el.TryGetProperty("links", out var links) && links.ValueKind == JsonValueKind.Array)
            {
                foreach (var link in links.EnumerateArray())
                {
                    var href = link.TryGetProperty("href", out var lh) ? lh.GetString() : null;
                    var rel = link.TryGetProperty("rel", out var lr) ? lr.GetString() : null;
                    var render = link.TryGetProperty("render", out var lren) ? lren.GetString() : null;
                    if (string.IsNullOrWhiteSpace(href) || !string.Equals(render, "image", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (string.Equals(rel, "preview", StringComparison.OrdinalIgnoreCase) && previewUrl is null)
                    {
                        previewUrl = ContentHttp.EnsureHttps(href);
                    }
                    else if (!isVideo && href.Contains("~medium.", StringComparison.OrdinalIgnoreCase))
                    {
                        mediumImgUrl = ContentHttp.EnsureHttps(href);
                        if (link.TryGetProperty("width", out var lw) && lw.TryGetInt32(out var w)) width = w;
                        if (link.TryGetProperty("height", out var lh2) && lh2.TryGetInt32(out var h)) height = h;
                    }
                }
            }

            var id = nasaId ?? Guid.NewGuid().ToString("N");
            var downloadUrl = isVideo ? string.Empty : (mediumImgUrl ?? previewUrl ?? string.Empty);
            if (!isVideo && string.IsNullOrEmpty(downloadUrl) && string.IsNullOrEmpty(manifestUrl))
            {
                continue;
            }

            items.Add(new RemoteWallpaper(
                Id: id,
                ProviderId: "nasa",
                Title: string.IsNullOrWhiteSpace(title) ? id : title.Trim(),
                Kind: isVideo ? WallpaperKind.Video : WallpaperKind.Image,
                IsAnimated: isVideo,
                DownloadUrl: downloadUrl,
                ThumbnailUrl: previewUrl ?? mediumImgUrl,
                PageUrl: $"https://images.nasa.gov/details/{Uri.EscapeDataString(id)}",
                Width: width,
                Height: height,
                Author: author.Trim(),
                License: "Public-Domain",
                LicenseUrl: "https://www.nasa.gov/nasa-brand-center/images-and-media/",
                FileExtension: isVideo ? ".mp4" : ".jpg",
                AssetManifestUrl: manifestUrl is null ? null : ContentHttp.EnsureHttps(manifestUrl)));
        }

        return items;
    }
}

/// <summary>
/// Wikimedia Commons API (images, animated GIFs, WebM/OGV videos, no API key required).
/// Gracefully handles CirrusSearch busy responses.
/// </summary>
public sealed partial class WikimediaCommonsProvider(HttpClient http) : IContentProvider
{
    private const string Endpoint = "https://commons.wikimedia.org/w/api.php";

    public string Id => "wikimedia";
    public string DisplayName => "Wikimedia Commons";
    public bool SupportsVideos => true;

    public async Task<ContentSearchResult> SearchAsync(ContentSearchQuery query, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query.Query))
        {
            return new ContentSearchResult(Id, []);
        }

        var limit = Math.Clamp(query.PageSize, 1, 30);
        var offset = (Math.Max(1, query.Page) - 1) * limit;
        var term = query.Filter switch
        {
            ContentMediaFilter.Animated => $"filetype:video|bitmap {query.Query.Trim()}",
            _ => query.Query.Trim(),
        };

        var url = $"{Endpoint}?action=query&generator=search&gsrnamespace=6"
            + $"&gsrsearch={Uri.EscapeDataString(term)}&gsrlimit={limit}&gsroffset={offset}"
            + "&prop=imageinfo&iiprop=url|size|mime|extmetadata&iiurlwidth=528&format=json";

        try
        {
            using var resp = await http.GetAsync(url, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return new ContentSearchResult(Id, [], $"Wikimedia respondió {(int)resp.StatusCode}.");
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            var root = doc.RootElement;

            if (root.TryGetProperty("error", out var error))
            {
                var info = error.TryGetProperty("info", out var ie) ? ie.GetString() : "Servicio ocupado.";
                return new ContentSearchResult(Id, [], $"Wikimedia: {info}");
            }

            return new ContentSearchResult(Id, ParseResults(root, query.Filter));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException)
        {
            return new ContentSearchResult(Id, [], $"Wikimedia no disponible: {ex.Message}");
        }
    }

    private static List<RemoteWallpaper> ParseResults(JsonElement root, ContentMediaFilter filter)
    {
        if (!root.TryGetProperty("query", out var q)
            || !q.TryGetProperty("pages", out var pages)
            || pages.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        var items = new List<RemoteWallpaper>();
        foreach (var prop in pages.EnumerateObject())
        {
            var page = prop.Value;
            if (!page.TryGetProperty("imageinfo", out var infoArr)
                || infoArr.ValueKind != JsonValueKind.Array
                || infoArr.GetArrayLength() == 0)
            {
                continue;
            }

            var info = infoArr[0];
            var mime = info.TryGetProperty("mime", out var mEl) ? mEl.GetString() ?? string.Empty : string.Empty;
            var rawUrl = info.TryGetProperty("url", out var uEl) ? uEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(rawUrl))
            {
                continue;
            }

            var isVideo = mime.StartsWith("video/", StringComparison.OrdinalIgnoreCase);
            var isGif = string.Equals(mime, "image/gif", StringComparison.OrdinalIgnoreCase);
            var isSupportedImage = mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(mime, "image/svg+xml", StringComparison.OrdinalIgnoreCase);
            if (!isVideo && !isSupportedImage)
            {
                continue;
            }

            if (filter == ContentMediaFilter.Animated && !isVideo && !isGif)
            {
                continue;
            }

            if (filter == ContentMediaFilter.Images && (isVideo || isGif))
            {
                continue;
            }

            var rawTitle = (page.TryGetProperty("title", out var tEl) ? tEl.GetString() : null) ?? prop.Name;
            if (rawTitle.StartsWith("File:", StringComparison.OrdinalIgnoreCase))
            {
                rawTitle = rawTitle[5..];
            }

            rawTitle = Path.GetFileNameWithoutExtension(rawTitle);
            var thumb = info.TryGetProperty("thumburl", out var thEl) ? thEl.GetString() : (isVideo ? null : rawUrl);
            var pageUrl = info.TryGetProperty("descriptionurl", out var dEl) ? dEl.GetString() : null;
            var width = info.TryGetProperty("width", out var wEl) && wEl.TryGetInt32(out var w) ? w : 0;
            var height = info.TryGetProperty("height", out var hEl) && hEl.TryGetInt32(out var h) ? h : 0;

            var author = "Wikimedia Commons";
            var license = "CC";
            string? licenseUrl = null;
            if (info.TryGetProperty("extmetadata", out var meta) && meta.ValueKind == JsonValueKind.Object)
            {
                if (TryGetMetaValue(meta, "Artist", out var artistRaw))
                {
                    var cleaned = StripHtml(artistRaw);
                    if (!string.IsNullOrWhiteSpace(cleaned))
                    {
                        author = cleaned;
                    }
                }

                if (TryGetMetaValue(meta, "LicenseShortName", out var licRaw) && !string.IsNullOrWhiteSpace(licRaw))
                {
                    license = licRaw.Trim();
                }

                if (TryGetMetaValue(meta, "LicenseUrl", out var licUrlRaw) && !string.IsNullOrWhiteSpace(licUrlRaw))
                {
                    licenseUrl = licUrlRaw.Trim();
                }
            }

            var ext = Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri)
                ? Path.GetExtension(uri.AbsolutePath).ToLowerInvariant()
                : string.Empty;
            if (string.IsNullOrEmpty(ext))
            {
                ext = isVideo ? ".webm" : (isGif ? ".gif" : ".jpg");
            }

            items.Add(new RemoteWallpaper(
                Id: prop.Name,
                ProviderId: "wikimedia",
                Title: rawTitle.Replace('_', ' ').Trim(),
                Kind: isVideo ? WallpaperKind.Video : WallpaperKind.Image,
                IsAnimated: isVideo || isGif,
                DownloadUrl: ContentHttp.EnsureHttps(rawUrl),
                ThumbnailUrl: thumb is null ? null : ContentHttp.EnsureHttps(thumb),
                PageUrl: pageUrl,
                Width: width,
                Height: height,
                Author: author,
                License: license,
                LicenseUrl: licenseUrl,
                FileExtension: ext));
        }

        return items;
    }

    private static bool TryGetMetaValue(JsonElement meta, string key, out string value)
    {
        value = string.Empty;
        if (meta.TryGetProperty(key, out var obj)
            && obj.TryGetProperty("value", out var v)
            && v.ValueKind == JsonValueKind.String)
        {
            value = v.GetString() ?? string.Empty;
            return true;
        }

        return false;
    }

    private static string StripHtml(string raw) =>
        WebUtility.HtmlDecode(HtmlTagRegex().Replace(raw, string.Empty)).Trim();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex HtmlTagRegex();
}

/// <summary>Runs multiple permitted providers concurrently with per-provider failure isolation.</summary>
public sealed class ContentAggregator(IReadOnlyList<IContentProvider> providers)
{
    public IReadOnlyList<IContentProvider> Providers => providers;

    public async Task<(IReadOnlyList<RemoteWallpaper> Items, IReadOnlyList<string> Warnings)> SearchAsync(
        ContentSearchQuery query,
        string? onlyProviderId = null,
        CancellationToken ct = default)
    {
        var selected = string.IsNullOrWhiteSpace(onlyProviderId)
            ? providers
            : providers.Where(p => string.Equals(p.Id, onlyProviderId, StringComparison.OrdinalIgnoreCase)).ToList();

        if (selected.Count == 0 || string.IsNullOrWhiteSpace(query.Query))
        {
            return ([], []);
        }

        var results = await Task.WhenAll(selected.Select(p => p.SearchAsync(query, ct))).ConfigureAwait(false);
        var items = new List<RemoteWallpaper>();
        var warnings = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var result in results)
        {
            if (!string.IsNullOrWhiteSpace(result.Warning))
            {
                warnings.Add(result.Warning);
            }

            foreach (var item in result.Items)
            {
                var key = $"{item.ProviderId}:{item.Id}";
                if (seen.Add(key))
                {
                    items.Add(item);
                }
            }
        }

        return (items, warnings);
    }

    public IContentProvider? FindProvider(string providerId) =>
        providers.FirstOrDefault(p => string.Equals(p.Id, providerId, StringComparison.OrdinalIgnoreCase));
}
