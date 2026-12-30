using System.Net.Http.Headers;
using System.Text.Json;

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

/// <summary>Contract for permitted online wallpaper sources (ADR-0009).</summary>
public interface IContentProvider
{
    string Id { get; }
    string DisplayName { get; }
    bool SupportsVideos { get; }

    Task<ContentSearchResult> SearchAsync(ContentSearchQuery query, CancellationToken ct = default);

    /// <summary>Resolves lazy download URLs for sources that publish them separately.</summary>
    Task<string?> ResolveDownloadUrlAsync(RemoteWallpaper item, CancellationToken ct = default) =>
        Task.FromResult<string?>(item.DownloadUrl);
}

public sealed record WorkshopEntry(
    string Id,
    string Title,
    string Author,
    string Category,
    List<string>? Tags,
    WallpaperKind Kind,
    bool IsAnimated,
    string DownloadUrl,
    string? ThumbnailUrl,
    string? PageUrl,
    int Width,
    int Height,
    string License,
    string? LicenseUrl,
    string FileExtension);

public sealed class WorkshopCatalog
{
    public int Schema { get; set; } = 1;
    public List<WorkshopEntry> Items { get; set; } = [];
}

public static class ContentHttp
{
    public const string UserAgentProduct = "AetherWall";
    public static readonly string UserAgentVersion = typeof(ContentHttp).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    public static HttpClient CreateClient(TimeSpan? timeout = null)
    {
        var client = new HttpClient { Timeout = timeout ?? TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue(UserAgentProduct, UserAgentVersion));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    public static string EnsureHttps(string url)
    {
        var upgraded = url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            ? "https://" + url[7..]
            : url;
        return upgraded.Replace(" ", "%20", StringComparison.Ordinal);
    }
}

/// <summary>
/// Lightweight curated AetherWall Workshop catalog hosted as a single JSON file on GitHub
/// (with automatic offline fallback to the local bundled copy). Supports animated MP4/WebM/GIF and future .awp packages.
/// </summary>
public sealed class WorkshopCatalogProvider(
    HttpClient http,
    string? remoteUrl = null,
    string? localFallbackPath = null) : IContentProvider
{
    public const string DefaultCatalogUrl = "https://raw.githubusercontent.com/Alesimm/AetherWall/main/catalog/workshop.json";

    private readonly string _remoteUrl = remoteUrl ?? DefaultCatalogUrl;
    private readonly string _localFallbackPath = localFallbackPath ?? Path.Combine(AppContext.BaseDirectory, "catalog", "workshop.json");

    public string Id => "workshop";
    public string DisplayName => "Workshop";
    public bool SupportsVideos => true;

    public async Task<ContentSearchResult> SearchAsync(ContentSearchQuery query, CancellationToken ct = default)
    {
        WorkshopCatalog? catalog = null;
        string? warning = null;

        try
        {
            using var resp = await http.GetAsync(_remoteUrl, ct).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
            {
                await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                catalog = await JsonSerializer.DeserializeAsync(stream, CoreJsonContext.Default.WorkshopCatalog, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or OperationCanceledException)
        {
            // Un OperationCanceledException sin que nadie cancelara es que se agotó el tiempo de espera.
            warning = "Workshop sin conexión (mostrando catálogo local).";
        }

        if (catalog is null && File.Exists(_localFallbackPath))
        {
            try
            {
                await using var fs = File.OpenRead(_localFallbackPath);
                catalog = await JsonSerializer.DeserializeAsync(fs, CoreJsonContext.Default.WorkshopCatalog, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
            }
        }

        if (catalog is null)
        {
            return new ContentSearchResult(Id, [], warning ?? "No se pudo cargar el catálogo Workshop.");
        }

        // El catálogo cabe entero en la primera página.
        if (query.Page > 1)
        {
            return new ContentSearchResult(Id, []);
        }

        var term = query.Query.Trim();
        var isBrowseAll = term.Length == 0 || term.Equals("popular", StringComparison.OrdinalIgnoreCase);

        var items = new List<RemoteWallpaper>();
        foreach (var entry in catalog.Items)
        {
            if (query.Filter == ContentMediaFilter.Animated && !entry.IsAnimated && entry.Kind != WallpaperKind.Video)
            {
                continue;
            }

            if (query.Filter == ContentMediaFilter.Images && (entry.IsAnimated || entry.Kind == WallpaperKind.Video))
            {
                continue;
            }

            if (!isBrowseAll && !MatchesTerm(entry, term) && !MatchesTerm(entry, DiscoverTerms.ToEnglish(term)))
            {
                continue;
            }

            items.Add(new RemoteWallpaper(
                Id: entry.Id,
                ProviderId: Id,
                Title: entry.Title,
                Kind: entry.Kind,
                IsAnimated: entry.IsAnimated,
                DownloadUrl: ContentHttp.EnsureHttps(entry.DownloadUrl),
                ThumbnailUrl: entry.ThumbnailUrl is null ? null : ContentHttp.EnsureHttps(entry.ThumbnailUrl),
                PageUrl: entry.PageUrl,
                Width: entry.Width,
                Height: entry.Height,
                Author: entry.Author,
                License: entry.License,
                LicenseUrl: entry.LicenseUrl,
                FileExtension: entry.FileExtension));
        }

        return new ContentSearchResult(Id, items, warning);
    }

    private static bool MatchesTerm(WorkshopEntry entry, string term)
    {
        if (entry.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
            || entry.Category.Contains(term, StringComparison.OrdinalIgnoreCase)
            || entry.Author.Contains(term, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return entry.Tags is { Count: > 0 }
            && entry.Tags.Any(t => t.Contains(term, StringComparison.OrdinalIgnoreCase)
                || term.Contains(t, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
/// Wallhaven official v1 JSON API (SFW purity=100 by default, widescreen 16:9/16:10/21:9 >= 1080p,
/// 45 req/min without API key; optional user key via AETHERWALL_WALLHAVEN_API_KEY).
/// Great source for anime, cars, cyberpunk, dark minimalist, and landscape wallpapers.
/// </summary>
public sealed class WallhavenProvider(HttpClient http, string? apiKey = null) : IContentProvider
{
    public const string ApiKeyEnvVar = "AETHERWALL_WALLHAVEN_API_KEY";
    private const string Endpoint = "https://wallhaven.cc/api/v1/search";

    private readonly string? _apiKey = string.IsNullOrWhiteSpace(apiKey)
        ? Environment.GetEnvironmentVariable(ApiKeyEnvVar)?.Trim()
        : apiKey.Trim();

    public string Id => "wallhaven";
    public string DisplayName => "Wallhaven";
    public bool SupportsVideos => false;

    public async Task<ContentSearchResult> SearchAsync(ContentSearchQuery query, CancellationToken ct = default)
    {
        if (query.Filter == ContentMediaFilter.Animated)
        {
            return new ContentSearchResult(Id, []);
        }

        var rawTerm = query.Query.Trim();
        var (categories, searchQuery, sorting) = MapQuery(rawTerm);
        var page = Math.Max(1, query.Page);

        var url = $"{Endpoint}?categories={categories}&purity=100&atleast=1920x1080&ratios=16x9,16x10,21x9&sorting={sorting}&page={page}";
        if (sorting == "toplist")
        {
            url += "&topRange=1M";
        }

        if (!string.IsNullOrEmpty(searchQuery))
        {
            url += $"&q={Uri.EscapeDataString(searchQuery)}";
        }

        if (!string.IsNullOrEmpty(_apiKey))
        {
            url += $"&apikey={Uri.EscapeDataString(_apiKey)}";
        }

        try
        {
            using var resp = await http.GetAsync(url, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return new ContentSearchResult(Id, [], $"Wallhaven respondió {(int)resp.StatusCode}.");
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            return new ContentSearchResult(Id, ParseResults(doc.RootElement));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return new ContentSearchResult(Id, [], "Wallhaven tardó demasiado en responder.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or InvalidOperationException)
        {
            return new ContentSearchResult(Id, [], $"Wallhaven no disponible: {ex.Message}");
        }
    }

    internal static (string Categories, string Query, string Sorting) MapQuery(string rawTerm)
    {
        if (string.IsNullOrWhiteSpace(rawTerm) || rawTerm.Equals("popular", StringComparison.OrdinalIgnoreCase))
        {
            return ("110", string.Empty, "toplist");
        }

        return rawTerm.ToLowerInvariant() switch
        {
            "anime" => ("010", string.Empty, "toplist"),
            "auto" or "autos" or "coche" or "coches" or "carro" or "carros" or "cars" or "car" => ("100", "car", "toplist"),
            "retro" or "synthwave" or "vaporwave" => ("110", "retro synthwave", "toplist"),
            "juegos" or "videojuegos" or "games" => ("110", "video games", "toplist"),
            "fantasia" or "fantasía" or "fantasy" => ("110", "fantasy art", "toplist"),
            "cyberpunk" => ("110", "cyberpunk", "toplist"),
            "espacio" or "space" => ("100", "space galaxy", "toplist"),
            "minimal" or "minimalista" => ("100", "minimalism dark", "toplist"),
            "paisajes" or "naturaleza" or "nature" or "landscape" => ("100", "landscape nature", "toplist"),
            _ => ("110", rawTerm, "relevance"),
        };
    }

    private static List<RemoteWallpaper> ParseResults(JsonElement root)
    {
        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var items = new List<RemoteWallpaper>();
        foreach (var el in data.EnumerateArray())
        {
            var path = el.TryGetProperty("path", out var pEl) ? pEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            var purity = el.TryGetProperty("purity", out var purEl) ? purEl.GetString() : "sfw";
            if (!string.Equals(purity, "sfw", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var id = el.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? Guid.NewGuid().ToString("N") : Guid.NewGuid().ToString("N");
            var category = el.TryGetProperty("category", out var cEl) ? cEl.GetString() ?? "general" : "general";
            var pageUrl = el.TryGetProperty("url", out var uEl) ? uEl.GetString() : null;
            var width = el.TryGetProperty("dimension_x", out var wx) && wx.TryGetInt32(out var w) ? w : 0;
            var height = el.TryGetProperty("dimension_y", out var wy) && wy.TryGetInt32(out var h) ? h : 0;
            var mime = el.TryGetProperty("file_type", out var ft) ? ft.GetString() ?? "image/jpeg" : "image/jpeg";
            var ext = mime.Contains("png", StringComparison.OrdinalIgnoreCase) ? ".png" : ".jpg";

            string? thumbUrl = null;
            if (el.TryGetProperty("thumbs", out var thumbs) && thumbs.ValueKind == JsonValueKind.Object)
            {
                thumbUrl = (thumbs.TryGetProperty("large", out var lg) ? lg.GetString() : null)
                    ?? (thumbs.TryGetProperty("small", out var sm) ? sm.GetString() : null);
            }

            var niceCat = category.Length == 0 ? "Fondo" : char.ToUpperInvariant(category[0]) + category[1..];
            items.Add(new RemoteWallpaper(
                Id: id,
                ProviderId: "wallhaven",
                Title: $"{niceCat} · {id}",
                Kind: WallpaperKind.Image,
                IsAnimated: false,
                DownloadUrl: ContentHttp.EnsureHttps(path),
                ThumbnailUrl: thumbUrl is null ? ContentHttp.EnsureHttps(path) : ContentHttp.EnsureHttps(thumbUrl),
                PageUrl: pageUrl,
                Width: width,
                Height: height,
                Author: "Wallhaven",
                License: "Wallhaven-SFW",
                LicenseUrl: pageUrl,
                FileExtension: ext));
        }

        return items;
    }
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

        if (selected.Count == 0)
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
