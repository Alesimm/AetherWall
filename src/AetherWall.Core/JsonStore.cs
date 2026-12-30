using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace AetherWall.Core;

/// <summary>Small JSON file store: tolerant reads, atomic writes (temp file + rename).</summary>
public sealed class JsonStore<T>(string path, JsonTypeInfo<T> typeInfo, Func<T, T>? afterLoad = null) where T : class, new()
{
    public string Path { get; } = path;

    /// <summary>Returns the stored value, or a new <typeparamref name="T"/> if the file is missing or unreadable.</summary>
    public T Load()
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (!File.Exists(Path))
                {
                    return new T();
                }

                using var stream = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var value = JsonSerializer.Deserialize(stream, typeInfo) ?? new T();
                return afterLoad is null ? value : afterLoad(value);
            }
            catch (JsonException)
            {
                // Corrupt file: keep a copy for diagnosis and start clean instead of crashing.
                try
                {
                    File.Copy(Path, Path + ".corrupt", overwrite: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }

                return new T();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 3)
            {
                Thread.Sleep(40); // the other process is mid-write (replacing a file can also deny access for an instant)
            }
        }
    }

    public void Save(T value)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var temp = Path + "." + Environment.ProcessId + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, value, typeInfo);
            stream.Flush(flushToDisk: true); // un apagón no debe dejar el archivo vacío
        }

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(temp, Path, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 5)
            {
                Thread.Sleep(40);
            }
            catch
            {
                File.Delete(temp); // no dejar restos junto al archivo bueno
                throw;
            }
        }
    }
}

public static class Stores
{
    public static JsonStore<AppState> State(string? path = null) =>
        new(path ?? AppPaths.StateFile, CoreJsonContext.Default.AppState, static state => state.Migrate());

    public static JsonStore<LibraryData> Library(string? path = null) =>
        new(path ?? AppPaths.LibraryFile, CoreJsonContext.Default.LibraryData);

    public static JsonStore<EngineStatus> Status(string? path = null) =>
        new(path ?? AppPaths.StatusFile, CoreJsonContext.Default.EngineStatus);
}
