using System.Text.Json.Serialization;

namespace AetherWall.Core;

public enum WallpaperKind
{
    Image,
    Video,
}

public sealed record LibraryItem(string Id, string Path, WallpaperKind Kind, DateTimeOffset AddedUtc);

public sealed class LibraryData
{
    public int Schema { get; set; } = 1;
    public List<LibraryItem> Items { get; set; } = [];
}

/// <summary>
/// What the engine should be showing. The app writes it, the engine watches it.
/// Keys of <see cref="Assignments"/> are monitor device names (e.g. \\.\DISPLAY1).
/// </summary>
public sealed class AppState
{
    public int Schema { get; set; } = 1;
    public Dictionary<string, string> Assignments
    {
        get;
        // The JSON reader hands us a case-sensitive dictionary; monitor names must not depend on case.
        set => field = new Dictionary<string, string>(value, StringComparer.OrdinalIgnoreCase);
    } = new(StringComparer.OrdinalIgnoreCase);
    public bool Muted { get; set; } = true;
    public bool PauseOnFullscreen { get; set; } = true;
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppState))]
[JsonSerializable(typeof(LibraryData))]
public sealed partial class CoreJsonContext : JsonSerializerContext;
