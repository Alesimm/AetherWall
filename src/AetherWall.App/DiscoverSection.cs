using System.Collections.ObjectModel;

namespace AetherWall.App;

/// <summary>Un bloque de resultados de Descubrir con su título: vídeos, interactivos o imágenes.</summary>
public sealed partial class DiscoverSection(int order, string title, string hint) : ObservableCollection<RemoteWallpaperItem>
{
    public int Order { get; } = order;
    public string Title { get; } = title;
    public string Hint { get; } = hint;
}
