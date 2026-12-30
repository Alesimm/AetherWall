namespace AetherWall.Core;

/// <summary>
/// Shaders que vienen con la app. El nombre sale de la primera línea del archivo («// Nombre — descripción»)
/// y las categorías de la línea «// Etiquetas: a, b».
/// </summary>
public sealed class BuiltInShaderProvider(string? directory = null) : IContentProvider
{
    private const string TagsPrefix = "// Etiquetas:";
    private readonly string _directory = directory ?? Path.Combine(AppContext.BaseDirectory, "catalog", "shaders");

    public string Id => "included";
    public string DisplayName => "Incluidos";
    public bool SupportsVideos => false;

    public Task<ContentSearchResult> SearchAsync(ContentSearchQuery query, CancellationToken ct = default)
    {
        if (query.Page > 1 || query.Filter == ContentMediaFilter.Images || !Directory.Exists(_directory))
        {
            return Task.FromResult(new ContentSearchResult(Id, []));
        }

        return Task.Run(() => new ContentSearchResult(Id, Find(DiscoverTerms.ToEnglish(query.Query))), ct);
    }

    private List<RemoteWallpaper> Find(string term)
    {
        var items = new List<RemoteWallpaper>();
        foreach (var path in Directory.EnumerateFiles(_directory, "*.hlsl").Order(StringComparer.OrdinalIgnoreCase))
        {
            string[] header;
            try
            {
                header = [.. File.ReadLines(path).Take(6)];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            var first = header.FirstOrDefault(l => l.StartsWith("//", StringComparison.Ordinal)) ?? string.Empty;
            var title = first.TrimStart('/').Split('—')[0].Trim();
            if (title.Length == 0)
            {
                title = Path.GetFileNameWithoutExtension(path);
            }

            var tags = header.FirstOrDefault(l => l.StartsWith(TagsPrefix, StringComparison.Ordinal))?[TagsPrefix.Length..] ?? string.Empty;
            if (term.Length > 0
                && !title.Contains(term, StringComparison.OrdinalIgnoreCase)
                && !tags.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            items.Add(new RemoteWallpaper(
                Id: Path.GetFileNameWithoutExtension(path),
                ProviderId: Id,
                Title: title,
                Kind: WallpaperKind.Shader,
                IsAnimated: true,
                DownloadUrl: path,
                ThumbnailUrl: null,
                PageUrl: null,
                Width: 0,
                Height: 0,
                Author: "AetherWall",
                License: "MIT",
                LicenseUrl: null,
                FileExtension: ".hlsl"));
        }

        return items;
    }
}
