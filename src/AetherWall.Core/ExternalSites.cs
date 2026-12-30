namespace AetherWall.Core;

public enum ExternalSiteGroup
{
    /// <summary>Webs de aficionados: anime, autos y juegos.</summary>
    Fans,

    /// <summary>Bancos de vídeo con licencia libre.</summary>
    Stock,
}

/// <summary>
/// Página que se abre en el navegador del usuario. AetherWall no lee ni descarga nada de ella:
/// solo construye la dirección de búsqueda. <c>{0}</c> es el término ya codificado.
/// </summary>
public sealed record ExternalSite(string Name, ExternalSiteGroup Group, string HomeUrl, string? SearchUrl)
{
    public string BuildUrl(string? term)
    {
        var text = DiscoverTerms.ToEnglish(term);
        if (SearchUrl is null || text.Length == 0)
        {
            return HomeUrl;
        }

        return SearchUrl.Replace("{0}", Uri.EscapeDataString(text), StringComparison.Ordinal);
    }
}

public static class ExternalSites
{
    public static IReadOnlyList<ExternalSite> All { get; } =
    [
        new("MotionBGs", ExternalSiteGroup.Fans, "https://motionbgs.com/", "https://motionbgs.com/search?q={0}"),
        new("MoeWalls", ExternalSiteGroup.Fans, "https://moewalls.com/", "https://moewalls.com/?s={0}"),
        new("DesktopHut", ExternalSiteGroup.Fans, "https://www.desktophut.com/", "https://www.desktophut.com/search/{0}"),
        // Sin búsqueda directa comprobada: abre la portada.
        new("MyLiveWallpapers", ExternalSiteGroup.Fans, "https://mylivewallpapers.com/", null),
        new("Pixabay", ExternalSiteGroup.Stock, "https://pixabay.com/videos/", "https://pixabay.com/videos/search/{0}/"),
        new("Coverr", ExternalSiteGroup.Stock, "https://coverr.co/", "https://coverr.co/s?q={0}"),
        new("Mixkit", ExternalSiteGroup.Stock, "https://mixkit.co/free-stock-video/", "https://mixkit.co/free-stock-video/{0}/"),
    ];
}

/// <summary>Las fuentes están en inglés: traduce las categorías que se escriben en español.</summary>
public static class DiscoverTerms
{
    private static readonly Dictionary<string, string> Translations = new(StringComparer.OrdinalIgnoreCase)
    {
        ["popular"] = "",
        ["populares"] = "",
        ["animated"] = "",
        ["animado"] = "",
        ["animados"] = "",
        ["auto"] = "cars",
        ["autos"] = "cars",
        ["coche"] = "cars",
        ["coches"] = "cars",
        ["carro"] = "cars",
        ["carros"] = "cars",
        ["car"] = "cars",
        ["paisaje"] = "nature",
        ["paisajes"] = "nature",
        ["naturaleza"] = "nature",
        ["landscape"] = "nature",
        ["espacio"] = "space",
        ["juego"] = "games",
        ["juegos"] = "games",
        ["videojuego"] = "games",
        ["videojuegos"] = "games",
        ["fantasia"] = "fantasy",
        ["fantasía"] = "fantasy",
        ["ciudad"] = "city",
        ["lluvia"] = "rain",
        ["bosque"] = "forest",
        ["mar"] = "ocean",
        ["océano"] = "ocean",
        ["minimalista"] = "minimal",
        ["montaña"] = "mountain",
        ["montañas"] = "mountain",
        ["playa"] = "beach",
        ["noche"] = "night",
        ["nieve"] = "snow",
        ["atardecer"] = "sunset",
        ["flores"] = "flowers",
    };

    public static string ToEnglish(string? term)
    {
        var text = (term ?? string.Empty).Trim();
        return Translations.TryGetValue(text, out var english) ? english : text;
    }

    /// <summary>Si el término ya es una de las palabras en inglés que usan las categorías.</summary>
    public static bool IsEnglish(string term) => Translations.Values.Contains(term, StringComparer.OrdinalIgnoreCase);
}
