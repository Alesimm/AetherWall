using System.Reflection;
using AetherWall.Core;
using AetherWall.Engine;
using Velopack;
using Velopack.Sources;

namespace AetherWall.App;

internal enum UpdateCheckStatus
{
    PortableMode,
    UpToDate,
    UpdateAvailable,
    Error,
}

internal sealed record UpdateCheckResult(
    UpdateCheckStatus Status,
    string Message,
    string? TargetVersion = null,
    UpdateInfo? UpdateInfo = null);

/// <summary>
/// Wraps Velopack's <see cref="UpdateManager"/> so the UI can check, download, and apply delta updates
/// cleanly without breaking portable single-file builds (ADR-0007).
/// </summary>
internal sealed class UpdateService
{
    private readonly UpdateManager _manager;

    public UpdateService()
    {
        var spec = UpdateConfig.Resolve();
        IUpdateSource source = spec.Kind switch
        {
            UpdateSourceKind.Url => new SimpleWebSource(spec.Location),
            UpdateSourceKind.LocalDirectory => new SimpleFileSource(new DirectoryInfo(spec.Location)),
            _ => new GithubSource(spec.Location, spec.AccessToken, spec.IncludePrereleases),
        };
        _manager = new UpdateManager(source);
    }

    public bool IsInstalled => _manager.IsInstalled;

    public static string CurrentVersion => UpdateConfig.CurrentDisplayVersion(Assembly.GetExecutingAssembly());

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        if (!IsInstalled)
        {
            return new UpdateCheckResult(
                UpdateCheckStatus.PortableMode,
                "Modo portable · usa el instalador para activar actualizaciones automáticas.");
        }

        try
        {
            var info = await _manager.CheckForUpdatesAsync().ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            if (info is null)
            {
                return new UpdateCheckResult(
                    UpdateCheckStatus.UpToDate,
                    $"Estás en la última versión ({CurrentVersion}).");
            }

            var target = UpdateConfig.FormatDisplayVersion(info.TargetFullRelease.Version.ToString());
            return new UpdateCheckResult(
                UpdateCheckStatus.UpdateAvailable,
                $"Nueva versión disponible: {target}.",
                target,
                info);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or TimeoutException)
        {
            Log.Error("Update check failed", ex);
            return new UpdateCheckResult(
                UpdateCheckStatus.Error,
                "No se pudo comprobar si hay actualizaciones.");
        }
    }

    public async Task DownloadAndApplyAsync(UpdateInfo updateInfo, Action<int>? onProgress = null, CancellationToken ct = default)
    {
        await _manager.DownloadUpdatesAsync(updateInfo, onProgress, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        // Shut down the background engine cleanly before Velopack swaps files and restarts the app.
        StopEngineBestEffort();
        _manager.ApplyUpdatesAndRestart(updateInfo.TargetFullRelease);
    }

    /// <summary>
    /// Asks the running engine (and any --webhost children) to exit cleanly over IPC.
    /// Used before Velopack updates and during uninstall hooks so no files remain locked.
    /// </summary>
    public static void StopEngineBestEffort()
    {
        if (!EngineHost.IsRunning())
        {
            return;
        }

        try
        {
            IpcClient.SendAsync(new IpcRequest(IpcCommands.Shutdown), timeoutMs: 500)
                .GetAwaiter()
                .GetResult();
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException)
        {
        }

        var deadline = Environment.TickCount64 + 1500;
        while (EngineHost.IsRunning() && Environment.TickCount64 < deadline)
        {
            Thread.Sleep(50);
        }
    }
}
