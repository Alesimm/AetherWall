namespace AetherWall.Core;

/// <summary>Per-user locations. Nothing is ever written outside %LOCALAPPDATA%\AetherWall.</summary>
public static class AppPaths
{
    /// <summary>Set AETHERWALL_HOME to keep development/test data apart from the real profile.</summary>
    public static string Root { get; } = Environment.GetEnvironmentVariable("AETHERWALL_HOME") is { Length: > 0 } home
        ? Path.GetFullPath(home)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AetherWall");

    public static string DataDir => Path.Combine(Root, "data");
    public static string LogsDir => Path.Combine(Root, "logs");
    public static string StateFile => Path.Combine(DataDir, "state.json");
    public static string LibraryFile => Path.Combine(DataDir, "library.json");
}
