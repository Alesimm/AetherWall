using System.ComponentModel;
using AetherWall.Core;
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

    public Visibility VideoBadgeVisibility => Kind == WallpaperKind.Video ? Visibility.Visible : Visibility.Collapsed;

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

    /// <summary>What screen readers announce for the card.</summary>
    public override string ToString() => Kind == WallpaperKind.Video ? $"{Name}, vídeo" : $"{Name}, imagen";
}

/// <summary>An entry of the "where to apply" selector. Device is null for "all screens".</summary>
public sealed record TargetOption(string Label, string? Device)
{
    public override string ToString() => Label;
}
