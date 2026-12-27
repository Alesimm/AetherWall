using System.ComponentModel;
using AetherWall.Core;
using AetherWall.Engine;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace AetherWall.App;

/// <summary>One card in the gallery.</summary>
public sealed partial class WallpaperItem(LibraryItem item) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Id { get; } = item.Id;

    public string Path { get; } = item.Path;

    public WallpaperKind Kind { get; } = item.Kind;

    public string Name { get; } = System.IO.Path.GetFileNameWithoutExtension(item.Path);

    /// <summary>Human label for the bottom-left card pill.</summary>
    public string KindLabel { get; } = item.Kind switch
    {
        WallpaperKind.Video => "Vídeo",
        WallpaperKind.Web => "Web",
        WallpaperKind.Shader => "Shader",
        _ => System.IO.Path.GetExtension(item.Path).Equals(".gif", StringComparison.OrdinalIgnoreCase) ? "GIF" : "Imagen",
    };

    /// <summary>Segoe Fluent Icons glyph matching the card media type.</summary>
    public string KindGlyph { get; } = item.Kind switch
    {
        WallpaperKind.Video => "\uE714",
        WallpaperKind.Web => "\uE774",
        WallpaperKind.Shader => "\uE790",
        _ => "\uEB9F",
    };

    /// <summary>Small label on the card for wallpapers that move; empty for stills.</summary>
    public string Badge { get; } = item.Kind switch
    {
        WallpaperKind.Video => "VÍDEO",
        WallpaperKind.Web => "WEB",
        WallpaperKind.Shader => "SHADER",
        _ => System.IO.Path.GetExtension(item.Path).Equals(".gif", StringComparison.OrdinalIgnoreCase) ? "GIF" : string.Empty,
    };

    public Visibility BadgeVisibility => Badge.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public string MetadataText
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(MetadataText)));
            }
        }
    } = item.Kind switch
    {
        WallpaperKind.Video => "Vídeo",
        WallpaperKind.Web => "Fondo web",
        WallpaperKind.Shader => "Shader HLSL",
        _ => System.IO.Path.GetExtension(item.Path).Equals(".gif", StringComparison.OrdinalIgnoreCase) ? "GIF animado" : "Imagen",
    };

    public ImageSource? Thumbnail
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Thumbnail)));
        }
    }

    public bool IsActive
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ActiveVisibility)));
            }
        }
    }

    public Visibility ActiveVisibility => IsActive ? Visibility.Visible : Visibility.Collapsed;

    public bool IsFavorite
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FavoriteGlyph)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FavoriteOpacity)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FavoriteTip)));
            }
        }
    } = item.Favorite;

    /// <summary>Filled star when favourite, outline otherwise (Segoe Fluent Icons).</summary>
    public string FavoriteGlyph => IsFavorite ? "" : "";

    public double FavoriteOpacity => IsFavorite ? 1.0 : 0.55;

    public string FavoriteTip => IsFavorite ? "Quitar de favoritos" : "Añadir a favoritos";

    /// <summary>What screen readers announce for the card.</summary>
    public override string ToString() =>
        (Kind switch
        {
            WallpaperKind.Video => $"{Name}, vídeo",
            WallpaperKind.Web => $"{Name}, fondo web",
            WallpaperKind.Shader => $"{Name}, shader interactivo",
            _ => $"{Name}, imagen",
        }) + (IsFavorite ? ", favorito" : string.Empty);
}

/// <summary>An entry of the "where to apply" selector. Monitor is null for "all screens".</summary>
public sealed record TargetOption(string Label, MonitorInfo? Monitor)
{
    public override string ToString() => Label;
}

/// <summary>An entry of a settings drop-down: what the user reads and the value it stands for.</summary>
public sealed record Choice<T>(string Label, T Value)
{
    public override string ToString() => Label;
}
