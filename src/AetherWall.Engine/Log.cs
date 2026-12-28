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
            RotateIfNeeded(_path, MaxBytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _path = null;
        }
    }

    /// <summary>Guarda el registro anterior como .old cuando supera el tamaño máximo.</summary>
    internal static void RotateIfNeeded(string path, long maxBytes)
    {
        var info = new FileInfo(path);
        if (info.Exists && info.Length > maxBytes)
        {
            File.Move(path, path + ".old", overwrite: true);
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
                RotateIfNeeded(_path, MaxBytes); // el motor puede pasar semanas encendido
                File.AppendAllText(_path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {message}{Environment.NewLine}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Logging must never take the engine down.
        }
    }
}
