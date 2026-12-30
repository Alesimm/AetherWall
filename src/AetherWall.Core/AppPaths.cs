namespace AetherWall.Core;

/// <summary>Per-user locations. Nothing is ever written outside %LOCALAPPDATA%\AetherWall.</summary>
public static class AppPaths
{
    /// <summary>Set AETHERWALL_HOME to keep development/test data apart from the real profile.</summary>
    public static string Root { get; } = Environment.GetEnvironmentVariable("AETHERWALL_HOME") is { Length: > 0 } home
        ? Path.GetFullPath(home)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AetherWall");

    /// <summary>
    /// Empty for the real profile. With AETHERWALL_HOME set it is a short tag derived from that folder, so a
    /// development or test instance gets its own "already running" locks and never collides with the real one.
    /// </summary>
    public static string InstanceSuffix { get; } = Environment.GetEnvironmentVariable("AETHERWALL_HOME") is { Length: > 0 }
        ? "." + StableHash(Root.ToUpperInvariant()).ToString("x8", System.Globalization.CultureInfo.InvariantCulture)
        : string.Empty;

    public static string DataDir => Path.Combine(Root, "data");
    public static string LogsDir => Path.Combine(Root, "logs");
    public static string PackagesDir => Path.Combine(Root, "library", "packages");
    public static string DownloadsDir => Path.Combine(Root, "library", "downloads");
    public static string ThumbnailsDir => Path.Combine(Root, "cache", "thumbnails");
    public static string SearchCacheDir => Path.Combine(Root, "cache", "search");
    public static string WebViewCacheDir => Path.Combine(Root, "cache", "webview2");
    public static string StateFile => Path.Combine(DataDir, "state.json");
    public static string LibraryFile => Path.Combine(DataDir, "library.json");
    public static string LibraryDbFile => Path.Combine(DataDir, "library.db");
    public static string StatusFile => Path.Combine(DataDir, "engine-status.json");
    public static string PipeName => "AetherWall.Engine.Pipe" + InstanceSuffix;

    /// <summary>FNV-1a: string.GetHashCode changes on every run, this one does not.</summary>
    private static uint StableHash(string text)
    {
        var hash = 2166136261u;
        foreach (var c in text)
        {
            hash = (hash ^ c) * 16777619u;
        }

        return hash;
    }
}
