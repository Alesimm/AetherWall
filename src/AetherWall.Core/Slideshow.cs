namespace AetherWall.Core;

/// <summary>Reglas de la rotación automática de fondos. Sin Win32 para poder probarlas.</summary>
public static class Slideshow
{
    public const string All = "all";
    public const string Favorites = "favorites";

    public static readonly int[] IntervalChoices = [0, 5, 15, 30, 60, 180];

    /// <summary>Fondos que participan: existen en disco y, si son web, ya están aprobados.</summary>
    public static IReadOnlyList<string> Candidates(Library library, AppState state)
    {
        var source = state.SlideshowSource;
        if (source != Favorites && !library.Collections.Any(c => c.Id == source))
        {
            source = All; // la colección elegida ya no existe: mejor rotar todo que pararse sin avisar
        }

        return library.Items
            .Where(i => source switch
            {
                All => true,
                Favorites => i.Favorite,
                _ => library.IsInCollection(source, i.Id),
            })
            .Where(i => File.Exists(i.Path))
            .Where(i => i.Kind != WallpaperKind.Web || state.IsWebApproved(i.Path, AwpPackage.TryGetContentHash(i.Path)))
            .Select(i => i.Path)
            .ToList();
    }

    /// <summary>El siguiente fondo, o null si no hay otro distinto del actual.</summary>
    public static string? Next(IReadOnlyList<string> candidates, string current, bool shuffle, Random random)
    {
        var index = -1;
        for (var i = 0; i < candidates.Count; i++)
        {
            if (string.Equals(candidates[i], current, StringComparison.OrdinalIgnoreCase))
            {
                index = i;
                break;
            }
        }

        if (candidates.Count == 0 || (candidates.Count == 1 && index == 0))
        {
            return null;
        }

        if (!shuffle)
        {
            return candidates[(index + 1) % candidates.Count];
        }

        if (index < 0)
        {
            return candidates[random.Next(candidates.Count)];
        }

        var pick = random.Next(candidates.Count - 1);
        return candidates[pick >= index ? pick + 1 : pick];
    }

    /// <summary>
    /// Cambia el fondo de cada pantalla con fondo asignado. Las pantallas que mostraban lo mismo
    /// siguen mostrando lo mismo. Devuelve true si algo cambió.
    /// </summary>
    public static bool Advance(AppState state, IReadOnlyList<string> candidates, Random random)
    {
        var chosen = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var changed = false;
        foreach (var (monitor, current) in state.Assignments.ToList())
        {
            if (!chosen.TryGetValue(current, out var next))
            {
                chosen[current] = next = Next(candidates, current, state.SlideshowShuffle, random);
            }

            if (next is not null)
            {
                state.Assignments[monitor] = next;
                changed = true;
            }
        }

        return changed;
    }
}
