using System.ComponentModel;
using AetherWall.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace AetherWall.App;

/// <summary>View model for one online search result in the Discover view (M6).</summary>
public sealed partial class RemoteWallpaperItem(RemoteWallpaper remote) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public RemoteWallpaper Remote { get; } = remote;

    public string Title => Remote.Title;

    public string ProviderLabel => Remote.ProviderId switch
    {
        "workshop" => "Workshop",
        "wallhaven" => "Wallhaven",
        "pixabay" => "Pixabay",
        "included" => "Incluido con AetherWall",
        _ => Remote.ProviderId,
    };

    public string KindLabel => Remote.Kind switch
    {
        WallpaperKind.Video => "Vídeo",
        WallpaperKind.Web => "Web",
        WallpaperKind.Shader => "Shader",
        _ => Remote.IsAnimated ? "GIF" : "Imagen",
    };

    public string KindGlyph => Remote.Kind switch
    {
        WallpaperKind.Video => "\uE714",
        WallpaperKind.Web => "\uE774",
        WallpaperKind.Shader => "\uE790",
        _ => "\uEB9F",
    };

    public string MetaLine
    {
        get
        {
            var dims = Remote.Width > 0 && Remote.Height > 0 ? $" · {Remote.Width}×{Remote.Height}" : string.Empty;
            return $"{ProviderLabel}{dims}";
        }
    }

    public string Tooltip => $"{Remote.Title}\nAutor: {Remote.Author}\nLicencia: {Remote.License} ({ProviderLabel})";

    public ImageSource? Thumbnail
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Thumbnail)));
        }
    }

    public bool IsDownloading
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                NotifyDownloadState();
            }
        }
    }

    public string? LocalPath
    {
        get;
        set
        {
            if (!string.Equals(field, value, StringComparison.OrdinalIgnoreCase))
            {
                field = value;
                NotifyDownloadState();
            }
        }
    }

    public int DownloadPercent
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ActionLabel)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ActionName)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DownloadPercent)));
            }
        }
    }

    public bool IsDownloaded => !string.IsNullOrEmpty(LocalPath);

    public Visibility ProgressVisibility => IsDownloading ? Visibility.Visible : Visibility.Collapsed;

    public string ActionLabel => IsDownloading
        ? (DownloadPercent > 0 ? $"Cancelar ({DownloadPercent}%)" : "Cancelar")
        : (IsDownloaded ? "Aplicar" : "Descargar");

    /// <summary>Lo que lee un lector de pantalla en el botón: solo «Descargar» no dice qué se descarga.</summary>
    public string ActionName => $"{ActionLabel}: {Title}";

    internal CancellationTokenSource? DownloadCts { get; set; }

    /// <summary>What screen readers announce for the card.</summary>
    public override string ToString() => $"{Title}, {KindLabel}, {ProviderLabel}";

    private void NotifyDownloadState()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDownloading)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDownloaded)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ProgressVisibility)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ActionLabel)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ActionName)));
    }
}
