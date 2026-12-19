using AetherWall.Core;

namespace AetherWall.Engine;

/// <summary>Tiny append-only file log (%LOCALAPPDATA%\AetherWall\logs). Never throws.</summary>
public static class Log
{
    private const long MaxBytes = 512 * 1024;
    private static readonly Lock Gate = new();
    private static string? _path;

    public static void Init(string name)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LogsDir);
            _path = Path.Combine(AppPaths.LogsDir, name + ".log");
            var info = new FileInfo(_path);
            if (info.Exists && info.Length > MaxBytes)
            {
                File.Move(_path, _path + ".old", overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _path = null;
        }
    }

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message}: {ex.GetType().Name}: {ex.Message} (0x{ex.HResult:X8})");

    private static void Write(string level, string message)
    {
        if (_path is null)
        {
            return;
        }

        try
        {
            lock (Gate)
            {
                File.AppendAllText(_path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {message}{Environment.NewLine}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Logging must never take the engine down.
        }
    }
}
