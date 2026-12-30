using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace AetherWall.Core;

public readonly record struct DownloadProgress(long BytesReceived, long? TotalBytes)
{
    public int? Percent => TotalBytes is > 0
        ? (int)Math.Clamp((BytesReceived * 100L) / TotalBytes.Value, 0, 100)
        : null;
}

public sealed record DownloadResult(
    string FilePath,
    string AttributionPath,
    string Sha256,
    bool Deduplicated);

/// <summary>
/// Streaming wallpaper downloader with progress reporting, cancellation, HTTP Range resume (.part files),
/// bounded retries on transient failures, SHA-256 deduplication, and saved SPDX license/attribution sidecars.
/// </summary>
/// <param name="stallTimeout">Tiempo máximo sin recibir ni un byte; el límite de HttpClient solo cubre las cabeceras.</param>
public sealed class WallpaperDownloader(HttpClient http, string? downloadDir = null, TimeSpan? stallTimeout = null)
{
    private const int DefaultMaxRetries = 3;
    private const int BufferSize = 81920;
    private readonly TimeSpan _stallTimeout = stallTimeout ?? TimeSpan.FromSeconds(30);

    public string DownloadDirectory { get; } = downloadDir ?? AppPaths.DownloadsDir;

    /// <summary>Ruta del archivo si este resultado ya se descargó antes; si no, null.</summary>
    public string? FindDownloaded(RemoteWallpaper item)
    {
        var baseName = SanitizeFileName($"{item.ProviderId}-{item.Id}-{item.Title}");
        var path = Path.Combine(DownloadDirectory, baseName + ResolveExtension(item.FileExtension, item.DownloadUrl));
        return File.Exists(path) && File.Exists(path + ".attribution.json") ? path : null;
    }

    public async Task<DownloadResult> DownloadAsync(
        RemoteWallpaper item,
        IContentProvider? provider = null,
        IProgress<DownloadProgress>? progress = null,
        int maxRetries = DefaultMaxRetries,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(DownloadDirectory);

        var url = provider is not null
            ? await provider.ResolveDownloadUrlAsync(item, ct).ConfigureAwait(false)
            : item.DownloadUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            throw new InvalidOperationException($"No download URL available for '{item.Title}'.");
        }

        var ext = ResolveExtension(item.FileExtension, url);
        var baseName = SanitizeFileName($"{item.ProviderId}-{item.Id}-{item.Title}");
        var finalPath = Path.Combine(DownloadDirectory, baseName + ext);
        var partPath = finalPath + ".part";
        var attrPath = finalPath + ".attribution.json";

        // Fast-path: already downloaded with valid attribution sidecar.
        if (File.Exists(finalPath) && File.Exists(attrPath))
        {
            var existingHash = await ComputeSha256Async(finalPath, ct).ConfigureAwait(false);
            return new DownloadResult(finalPath, attrPath, existingHash, Deduplicated: true);
        }

        var attempts = 0;
        while (true)
        {
            attempts++;
            try
            {
                await DownloadWithResumeAsync(url, partPath, progress, ct).ConfigureAwait(false);
                break;
            }
            catch (Exception ex) when (IsTransient(ex) && attempts < Math.Max(1, maxRetries))
            {
                var delay = TimeSpan.FromMilliseconds(250 * Math.Pow(2, attempts - 1));
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }
        }

        var sha256 = await ComputeSha256Async(partPath, ct).ConfigureAwait(false);

        // Content-hash deduplication: if an identical file already exists in Downloads, reuse it.
        var duplicate = await FindExistingByHashAsync(sha256, finalPath, ct).ConfigureAwait(false);
        if (duplicate is not null)
        {
            TryDelete(partPath);
            var dupAttr = duplicate + ".attribution.json";
            return new DownloadResult(duplicate, dupAttr, sha256, Deduplicated: true);
        }

        File.Move(partPath, finalPath, overwrite: true);

        var attribution = new WallpaperAttribution(
            ProviderId: item.ProviderId,
            RemoteId: item.Id,
            Title: item.Title,
            Author: item.Author,
            License: item.License,
            LicenseUrl: item.LicenseUrl,
            OriginalPageUrl: item.PageUrl,
            SourceDownloadUrl: url,
            Sha256: sha256,
            DownloadedUtc: DateTimeOffset.UtcNow);
        await WriteAttributionAsync(attrPath, attribution, ct).ConfigureAwait(false);

        return new DownloadResult(finalPath, attrPath, sha256, Deduplicated: false);
    }

    private async Task DownloadWithResumeAsync(
        string url,
        string partPath,
        IProgress<DownloadProgress>? progress,
        CancellationToken ct)
    {
        try
        {
            if (!await TryDownloadAsync(url, partPath, progress, ct).ConfigureAwait(false))
            {
                // Lo que había a medias no corresponde al archivo del servidor: se empieza de cero.
                File.Delete(partPath);
                await TryDownloadAsync(url, partPath, progress, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new IOException("El servidor dejó de responder.");
        }
    }

    /// <summary>Descarga o reanuda. Devuelve false si el archivo a medias no se puede continuar.</summary>
    private async Task<bool> TryDownloadAsync(
        string url,
        string partPath,
        IProgress<DownloadProgress>? progress,
        CancellationToken ct)
    {
        var existingBytes = File.Exists(partPath) ? new FileInfo(partPath).Length : 0L;

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (existingBytes > 0)
        {
            request.Headers.Range = new RangeHeaderValue(existingBytes, null);
        }

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && existingBytes > 0)
        {
            // Solo vale si mide exactamente lo mismo que el archivo del servidor.
            return response.Content.Headers.ContentRange?.Length == existingBytes;
        }

        if ((int)response.StatusCode >= 500 || response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            throw new HttpRequestException($"Transient server error {(int)response.StatusCode}.", null, response.StatusCode);
        }

        response.EnsureSuccessStatusCode();
        if (string.Equals(response.Content.Headers.ContentType?.MediaType, "text/html", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("El servidor devolvió una página web en lugar del fondo.");
        }

        if (response.StatusCode == HttpStatusCode.PartialContent
            && response.Content.Headers.ContentRange?.From is { } from && from != existingBytes)
        {
            return false;
        }

        var resumed = response.StatusCode == HttpStatusCode.PartialContent && existingBytes > 0;
        var mode = resumed ? FileMode.Append : FileMode.Create;
        var received = resumed ? existingBytes : 0L;
        long? total = response.Content.Headers.ContentRange?.Length
            ?? (response.Content.Headers.ContentLength is { } len ? received + len : null);

        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var destination = new FileStream(partPath, mode, FileAccess.Write, FileShare.None, BufferSize, useAsync: true);
        var buffer = new byte[BufferSize];
        while (true)
        {
            stall.CancelAfter(_stallTimeout);
            var read = await source.ReadAsync(buffer, stall.Token).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            received += read;
            progress?.Report(new DownloadProgress(received, total));
        }

        await destination.FlushAsync(ct).ConfigureAwait(false);
        return true;
    }

    private async Task<string?> FindExistingByHashAsync(string sha256, string excludePath, CancellationToken ct)
    {
        foreach (var attrFile in Directory.EnumerateFiles(DownloadDirectory, "*.attribution.json"))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await using var fs = File.OpenRead(attrFile);
                var meta = await JsonSerializer.DeserializeAsync(fs, CoreJsonContext.Default.WallpaperAttribution, ct).ConfigureAwait(false);
                if (meta is not null && string.Equals(meta.Sha256, sha256, StringComparison.OrdinalIgnoreCase))
                {
                    var mediaPath = attrFile[..^".attribution.json".Length];
                    if (!string.Equals(mediaPath, excludePath, StringComparison.OrdinalIgnoreCase) && File.Exists(mediaPath))
                    {
                        return mediaPath;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
            }
        }

        return null;
    }

    private static async Task WriteAttributionAsync(string path, WallpaperAttribution attribution, CancellationToken ct)
    {
        var temp = path + ".tmp";
        await using (var fs = File.Create(temp))
        {
            await JsonSerializer.SerializeAsync(fs, attribution, CoreJsonContext.Default.WallpaperAttribution, ct).ConfigureAwait(false);
        }

        File.Move(temp, path, overwrite: true);
    }

    public static async Task<string> ComputeSha256Async(string path, CancellationToken ct = default)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true);
        var hash = await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }

    public static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new char[Math.Min(name.Length, 80)];
        var len = 0;
        foreach (var c in name)
        {
            if (len >= cleaned.Length)
            {
                break;
            }

            if (c is '.' && len > 0 && cleaned[len - 1] is '.')
            {
                continue;
            }

            cleaned[len++] = invalid.Contains(c) || c is ' ' or ':' or '/' or '\\' ? '_' : c;
        }

        var result = new string(cleaned, 0, len).Trim('_', '.', ' ');
        return result.Length == 0 ? "wallpaper" : result;
    }

    private static string ResolveExtension(string preferredExt, string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            var urlExt = Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
            if (MediaFormats.ImageExtensions.Contains(urlExt, StringComparer.OrdinalIgnoreCase)
                || MediaFormats.VideoExtensions.Contains(urlExt, StringComparer.OrdinalIgnoreCase))
            {
                return urlExt;
            }
        }

        return string.IsNullOrWhiteSpace(preferredExt) ? ".jpg" : preferredExt.ToLowerInvariant();
    }

    private static bool IsTransient(Exception ex) => ex switch
    {
        HttpRequestException h => h.StatusCode is null
            || (int)h.StatusCode >= 500
            || h.StatusCode == HttpStatusCode.TooManyRequests,
        IOException => true,
        _ => false,
    };

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
    }
}
