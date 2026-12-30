using System.Diagnostics;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using AetherWall.Core;
using AetherWall.Engine;
using Velopack;
using Velopack.Sources;

namespace AetherWall.App;

internal enum UpdateCheckStatus
{
    UpToDate,
    UpdateAvailable,
    Error,
}

internal sealed record UpdateCheckResult(
    UpdateCheckStatus Status,
    string Message,
    string? TargetVersion = null,
    UpdateInfo? VelopackInfo = null,
    string? PortableInstallerUrl = null,
    string? ReleasePageUrl = null,
    string? PortableInstallerSha256 = null);

/// <summary>
/// Checks, downloads, and applies AetherWall updates seamlessly in both Velopack-installed mode
/// (delta updates + automatic restart) and portable mode (GitHub Releases API check + one-click installer).
/// </summary>
internal sealed class UpdateService
{
    private const string GitHubReleasesApi = "https://api.github.com/repos/Alesimm/AetherWall/releases?per_page=5";
    private static readonly HttpClient Http = CreateHttpClient();

    private readonly UpdateManager _manager;
    private readonly UpdateFeedSpec _spec;

    public UpdateService()
    {
        // Las versiones preliminares solo se ofrecen a quien ya usa una.
        _spec = UpdateConfig.Resolve(includePrereleases: CurrentVersion.Contains('-', StringComparison.Ordinal));
        IUpdateSource source = _spec.Kind switch
        {
            UpdateSourceKind.Url => new SimpleWebSource(_spec.Location),
            UpdateSourceKind.LocalDirectory => new SimpleFileSource(new DirectoryInfo(_spec.Location)),
            _ => new GithubSource(_spec.Location, _spec.AccessToken, _spec.IncludePrereleases),
        };
        _manager = new UpdateManager(source);
    }

    public bool IsInstalled => _manager.IsInstalled;

    public static string CurrentVersion => UpdateConfig.CurrentDisplayVersion(Assembly.GetExecutingAssembly());

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        if (IsInstalled)
        {
            return await CheckViaVelopackAsync(ct).ConfigureAwait(false);
        }

        return await CheckPortableViaGitHubAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Descarga e instala. Si vuelve sin error es que no había nada que instalar solo
    /// y se abrió la página de descarga en el navegador.
    /// </summary>
    public async Task DownloadAndApplyAsync(UpdateCheckResult available, Action<int>? onProgress = null, CancellationToken ct = default)
    {
        if (available.VelopackInfo is { } vInfo)
        {
            await _manager.DownloadUpdatesAsync(vInfo, onProgress, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            StopEngineBestEffort();
            _manager.ApplyUpdatesAndRestart(vInfo.TargetFullRelease);
            return;
        }

        if (!string.IsNullOrEmpty(available.PortableInstallerUrl) && !string.IsNullOrEmpty(available.PortableInstallerSha256))
        {
            var tempSetup = Path.Combine(Path.GetTempPath(), $"AetherWall-Setup-{available.TargetVersion ?? "latest"}.exe");
            await DownloadFileWithProgressAsync(available.PortableInstallerUrl, tempSetup, onProgress, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            // Nunca se ejecuta un instalador que no coincida con la huella publicada en la release.
            var hash = await WallpaperDownloader.ComputeSha256Async(tempSetup, ct).ConfigureAwait(false);
            if (!string.Equals(hash, available.PortableInstallerSha256, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(tempSetup);
                throw new InvalidOperationException("La huella del instalador descargado no coincide.");
            }

            StopEngineBestEffort();
            Process.Start(new ProcessStartInfo(tempSetup) { UseShellExecute = true })?.Dispose();
            Environment.Exit(0);
            return;
        }

        if (!Uri.TryCreate(available.ReleasePageUrl, UriKind.Absolute, out var page) || page.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException("La versión no tiene instalador ni página de descarga.");
        }

        Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true })?.Dispose();
    }

    private async Task<UpdateCheckResult> CheckViaVelopackAsync(CancellationToken ct)
    {
        try
        {
            var info = await _manager.CheckForUpdatesAsync().ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            if (info is null)
            {
                return new UpdateCheckResult(UpdateCheckStatus.UpToDate, $"Actualizado ({CurrentVersion})");
            }

            var target = UpdateConfig.FormatDisplayVersion(info.TargetFullRelease.Version.ToString());
            return new UpdateCheckResult(
                UpdateCheckStatus.UpdateAvailable,
                $"Nueva versión {target} disponible",
                target,
                VelopackInfo: info);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Velopack lanza tipos propios; comprobar versiones nunca debe romper nada.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Log.Error("Velopack update check failed", ex);
            return new UpdateCheckResult(UpdateCheckStatus.Error, "No se pudo comprobar actualizaciones");
        }
    }

    private async Task<UpdateCheckResult> CheckPortableViaGitHubAsync(CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, GitHubReleasesApi);
            if (!string.IsNullOrEmpty(_spec.AccessToken))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _spec.AccessToken);
            }

            using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(UpdateCheckStatus.Error, "No se pudo comprobar actualizaciones");
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return new UpdateCheckResult(UpdateCheckStatus.UpToDate, $"Actualizado ({CurrentVersion})");
            }

            foreach (var rel in doc.RootElement.EnumerateArray())
            {
                if (rel.TryGetProperty("draft", out var draft) && draft.GetBoolean())
                {
                    continue;
                }

                if (!_spec.IncludePrereleases && rel.TryGetProperty("prerelease", out var pre) && pre.GetBoolean())
                {
                    continue;
                }

                var tag = rel.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() : null;
                if (string.IsNullOrWhiteSpace(tag) || !UpdateConfig.IsNewerVersion(tag, CurrentVersion))
                {
                    continue;
                }

                string? setupUrl = null;
                string? setupSha256 = null;
                if (rel.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                {
                    foreach (var asset in assets.EnumerateArray())
                    {
                        var name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
                        if (string.Equals(name, "AetherWall-win-Setup.exe", StringComparison.OrdinalIgnoreCase))
                        {
                            setupUrl = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                            var digest = asset.TryGetProperty("digest", out var d) ? d.GetString() : null;
                            setupSha256 = digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..] : null;
                            break;
                        }
                    }
                }

                var htmlUrl = rel.TryGetProperty("html_url", out var h) ? h.GetString() : null;
                var display = UpdateConfig.FormatDisplayVersion(tag);
                return new UpdateCheckResult(
                    UpdateCheckStatus.UpdateAvailable,
                    $"Nueva versión {display} disponible",
                    display,
                    PortableInstallerUrl: setupUrl,
                    ReleasePageUrl: htmlUrl,
                    PortableInstallerSha256: setupSha256);
            }

            return new UpdateCheckResult(UpdateCheckStatus.UpToDate, $"Actualizado ({CurrentVersion})");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or InvalidOperationException or OperationCanceledException)
        {
            // Un OperationCanceledException sin que nadie cancelara es que se agotó el tiempo de espera.
            Log.Warn($"Portable update check failed: {ex.Message}");
            return new UpdateCheckResult(UpdateCheckStatus.Error, "No se pudo comprobar actualizaciones");
        }
    }

    private static async Task DownloadFileWithProgressAsync(string url, string destination, Action<int>? onProgress, CancellationToken ct)
    {
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        var total = resp.Content.Headers.ContentLength ?? -1L;
        await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var dst = File.Create(destination);
        var buffer = new byte[81920];
        long readTotal = 0;
        var lastPct = -1;
        while (true)
        {
            var read = await src.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            readTotal += read;
            if (total > 0)
            {
                var pct = (int)Math.Clamp((readTotal * 100) / total, 0, 100);
                if (pct != lastPct)
                {
                    lastPct = pct;
                    onProgress?.Invoke(pct);
                }
            }
        }
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("AetherWall", ContentHttp.UserAgentVersion));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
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
