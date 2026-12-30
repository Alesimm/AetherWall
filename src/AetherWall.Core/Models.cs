using System.Text.Json.Serialization;

namespace AetherWall.Core;

public enum WallpaperKind
{
    Image,
    Video,
    Web,
    Shader,
}

/// <summary>When a wallpaper stops playing because nobody can see it.</summary>
public enum PauseMode
{
    /// <summary>Keeps playing whatever is on top.</summary>
    Never,

    /// <summary>Only when one window fills the whole monitor, taskbar included (games, fullscreen video).</summary>
    Fullscreen,

    /// <summary>Whenever windows hide the desktop: fullscreen, maximized, or several side by side.</summary>
    Covered,
}

/// <summary>How a wallpaper that does not have the monitor's shape is placed on it.</summary>
public enum FitMode
{
    /// <summary>Scaled until it covers the monitor; what does not fit is cropped evenly.</summary>
    Fill,

    /// <summary>Scaled until it fits completely; black bars fill the rest.</summary>
    Fit,

    /// <summary>Stretched to the monitor's shape, ignoring proportions.</summary>
    Stretch,

    /// <summary>Shown at its own size, centred. Never scaled.</summary>
    Center,
}

/// <summary>High-level resource profile controlling deep suspend, EcoQoS and animation cache budgets.</summary>
public enum PerformanceProfile
{
    Eco,
    Balanced,
    HighPerformance,
}

public enum EcoQoSMode
{
    Never,
    WhenPaused,
    Always,
}

/// <summary>Concrete resource limits derived from a <see cref="PerformanceProfile"/>.</summary>
public sealed record PerformancePreset(
    TimeSpan DeepSuspendAfter,
    EcoQoSMode EcoQoS,
    long GifCacheBudgetBytes,
    PauseMode RecommendedPause,
    int ShaderTargetFps = 60)
{
    public static PerformancePreset For(PerformanceProfile profile) => profile switch
    {
        PerformanceProfile.Eco => new(
            DeepSuspendAfter: TimeSpan.FromSeconds(60),
            EcoQoS: EcoQoSMode.Always,
            GifCacheBudgetBytes: 128L * 1024 * 1024,
            RecommendedPause: PauseMode.Covered,
            ShaderTargetFps: 30),
        PerformanceProfile.HighPerformance => new(
            DeepSuspendAfter: Timeout.InfiniteTimeSpan,
            EcoQoS: EcoQoSMode.Never,
            GifCacheBudgetBytes: 384L * 1024 * 1024,
            RecommendedPause: PauseMode.Fullscreen,
            ShaderTargetFps: 60),
        _ => new(
            DeepSuspendAfter: TimeSpan.FromMinutes(5),
            EcoQoS: EcoQoSMode.WhenPaused,
            GifCacheBudgetBytes: 384L * 1024 * 1024,
            RecommendedPause: PauseMode.Covered,
            ShaderTargetFps: 60),
    };
}

/// <summary>Optional per-monitor overrides. Null fields inherit the global setting.</summary>
public sealed class MonitorSettings
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FitMode? Fit { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PauseMode? Pause { get; set; }

    [JsonIgnore]
    public bool IsEmpty => Fit is null && Pause is null;
}

public sealed record LibraryItem(string Id, string Path, WallpaperKind Kind, DateTimeOffset AddedUtc)
{
    public bool Favorite { get; init; }
}

public sealed class LibraryData
{
    public int Schema { get; set; } = 1;
    public List<LibraryItem> Items { get; set; } = [];
}

/// <summary>
/// What the engine should be showing. The app writes it, the engine watches it (and receives instant reload via IPC).
/// Keys of <see cref="Assignments"/> are stable monitor ids (see MonitorInfo.Id). Files written by 0.0.1
/// used device names (\\.\DISPLAY1), which Windows may hand to another monitor after a reconnection;
/// those keys are still understood, see <see cref="TryGetAssignment"/>.
/// </summary>
public sealed class AppState
{
    public const int CurrentSchema = 3;

    public int Schema { get; set; } = CurrentSchema;

    public Dictionary<string, string> Assignments
    {
        get;
        // The JSON reader hands us a case-sensitive dictionary; monitor names must not depend on case.
        set => field = new Dictionary<string, string>(value, StringComparer.OrdinalIgnoreCase);
    } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, MonitorSettings> MonitorOverrides
    {
        get;
        set => field = new Dictionary<string, MonitorSettings>(value, StringComparer.OrdinalIgnoreCase);
    } = new(StringComparer.OrdinalIgnoreCase);

    public bool Muted { get; set; } = true;

    public int Volume { get; set; } = 35;

    public PauseMode Pause { get; set; } = PauseMode.Covered;

    public FitMode Fit { get; set; } = FitMode.Fill;

    public PerformanceProfile Profile { get; set; } = PerformanceProfile.Balanced;

    /// <summary>Minutos entre cambios automáticos de fondo; 0 = desactivado.</summary>
    public int SlideshowMinutes { get; set; }

    /// <summary>De dónde salen los fondos: <see cref="Slideshow.All"/>, <see cref="Slideshow.Favorites"/> o el id de una colección.</summary>
    public string SlideshowSource { get; set; } = Slideshow.All;

    public bool SlideshowShuffle { get; set; }

    public const int MaxTransitionMs = 5000;

    /// <summary>Lo que tarda un fondo en fundirse con el siguiente; 0 = cambio directo.</summary>
    public int TransitionMs { get; set; } = 1000;

    /// <summary>Clave gratuita de Pixabay del propio usuario. Solo se guarda en este equipo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PixabayApiKey { get; set; }

    /// <summary>
    /// Fondos web aprobados por el usuario (docs/SECURITY.md). Cada entrada une la huella del contenido
    /// con la ruta: si el archivo cambia, hay que volver a aprobarlo.
    /// </summary>
    public HashSet<string> ApprovedWebWallpapers
    {
        get;
        set => field = new HashSet<string>(value, StringComparer.OrdinalIgnoreCase);
    } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Schema 1 only. Read to migrate, never written again.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? PauseOnFullscreen { get; set; }

    public bool IsWebApproved(string path, string? contentHash) =>
        contentHash is not null && ApprovedWebWallpapers.Contains(contentHash + "|" + path);

    public void ApproveWeb(string path, string contentHash)
    {
        // Las aprobaciones anteriores de la misma ruta dejan de valer.
        ApprovedWebWallpapers.RemoveWhere(e => e.EndsWith("|" + path, StringComparison.OrdinalIgnoreCase)
            || e.Equals(path, StringComparison.OrdinalIgnoreCase));
        ApprovedWebWallpapers.Add(contentHash + "|" + path);
    }

    public FitMode GetFit(string monitorId) =>
        MonitorOverrides.TryGetValue(monitorId, out var o) && o.Fit is { } fit ? fit : Fit;

    public PauseMode GetPause(string monitorId) =>
        MonitorOverrides.TryGetValue(monitorId, out var o) && o.Pause is { } pause ? pause : Pause;

    public void SetMonitorFit(string monitorId, FitMode? fit)
    {
        if (fit is null)
        {
            if (MonitorOverrides.TryGetValue(monitorId, out var existing))
            {
                existing.Fit = null;
                if (existing.IsEmpty)
                {
                    MonitorOverrides.Remove(monitorId);
                }
            }

            return;
        }

        if (!MonitorOverrides.TryGetValue(monitorId, out var settings))
        {
            settings = new MonitorSettings();
            MonitorOverrides[monitorId] = settings;
        }

        settings.Fit = fit;
    }

    public void SetMonitorPause(string monitorId, PauseMode? pause)
    {
        if (pause is null)
        {
            if (MonitorOverrides.TryGetValue(monitorId, out var existing))
            {
                existing.Pause = null;
                if (existing.IsEmpty)
                {
                    MonitorOverrides.Remove(monitorId);
                }
            }

            return;
        }

        if (!MonitorOverrides.TryGetValue(monitorId, out var settings))
        {
            settings = new MonitorSettings();
            MonitorOverrides[monitorId] = settings;
        }

        settings.Pause = pause;
    }

    /// <summary>The file assigned to a monitor, looked up by its stable id first and by its device name second.</summary>
    public bool TryGetAssignment(string monitorId, string deviceName, out string path)
    {
        if (Assignments.TryGetValue(monitorId, out var byId))
        {
            path = byId;
            return true;
        }

        if (Assignments.TryGetValue(deviceName, out var byDevice))
        {
            path = byDevice;
            return true;
        }

        path = string.Empty;
        return false;
    }

    /// <summary>Assigns a file to a monitor under its stable id, dropping the old device-name entry if there was one.</summary>
    public void SetAssignment(string monitorId, string deviceName, string path)
    {
        Assignments.Remove(deviceName);
        Assignments[monitorId] = path;
    }

    /// <summary>Removes the assignment of a monitor. Returns true when there was one.</summary>
    public bool ClearAssignment(string monitorId, string deviceName)
    {
        var byId = Assignments.Remove(monitorId);
        var byDevice = Assignments.Remove(deviceName);
        return byId || byDevice;
    }

    /// <summary>Brings a file written by an older version up to date. Safe to call on current files.</summary>
    public AppState Migrate()
    {
        if (Schema < 2)
        {
            // "Pause with fullscreen apps" off meant never pausing; on now also covers maximized windows.
            Pause = PauseOnFullscreen == false ? PauseMode.Never : PauseMode.Covered;
        }

        if (Schema < 3)
        {
            Profile = PerformanceProfile.Balanced;
        }

        PauseOnFullscreen = null;
        Schema = CurrentSchema;
        return this;
    }
}

/// <summary>One thing the engine could not do, in words the app can show as they are.</summary>
public sealed record EngineProblem(string Monitor, string File, string Message);

/// <summary>What the engine reports back. The engine writes it, the app reads it.</summary>
public sealed class EngineStatus
{
    public List<EngineProblem> Problems { get; set; } = [];
}

/// <summary>Request sent from the UI to the engine over the per-user named pipe.</summary>
public sealed record IpcRequest(string Command, bool? Paused = null);

/// <summary>Response sent from the engine back to the UI over the per-user named pipe.</summary>
public sealed record IpcResponse(
    bool Ok,
    bool Paused = false,
    int ActiveMonitors = 0,
    int DeepSuspendedMonitors = 0,
    long WorkingSetBytes = 0,
    List<EngineProblem>? Problems = null,
    string? Error = null);

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(AppState))]
[JsonSerializable(typeof(LibraryData))]
[JsonSerializable(typeof(EngineStatus))]
[JsonSerializable(typeof(IpcRequest))]
[JsonSerializable(typeof(IpcResponse))]
[JsonSerializable(typeof(WebManifest))]
[JsonSerializable(typeof(WallpaperAttribution))]
[JsonSerializable(typeof(WorkshopCatalog))]
public sealed partial class CoreJsonContext : JsonSerializerContext;
