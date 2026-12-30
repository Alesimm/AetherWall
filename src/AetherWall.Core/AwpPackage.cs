using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace AetherWall.Core;

public sealed record ResolvedWebWallpaper(
    string Id,
    string RootDir,
    string EntryRelativePath,
    string? PreviewPath,
    WebManifest Manifest,
    string ContentHash);

public sealed record AwpValidationResult(bool Ok, ResolvedWebWallpaper? Package, string? Error);

/// <summary>
/// Safe .awp (zip) package validator and extractor (docs/SECURITY.md &amp; docs/THREAT_MODEL.md).
/// Enforces archive size, extracted byte budget, entry count, compression ratio (anti zip-bomb),
/// rejects path traversal, absolute paths, Windows Alternate Data Streams, and Unix symlinks.
/// </summary>
public static class AwpPackage
{
    public const long MaxArchiveBytes = 100L * 1024 * 1024;
    public const long MaxExtractedBytes = 250L * 1024 * 1024;
    public const int MaxFileCount = 500;
    public const double MaxCompressionRatio = 50.0;
    public const long RatioCheckMinBytes = 1024L * 1024; // 1 MB

    public static AwpValidationResult Resolve(string path, string? packagesRoot = null)
    {
        if (!File.Exists(path))
        {
            return new(false, null, $"No se encuentra «{Path.GetFileName(path)}».");
        }

        var ext = Path.GetExtension(path);
        if (ext.Equals(".html", StringComparison.OrdinalIgnoreCase) || ext.Equals(".htm", StringComparison.OrdinalIgnoreCase))
        {
            return ResolveLooseHtml(path, packagesRoot ?? AppPaths.PackagesDir);
        }

        if (ext.Equals(".awp", StringComparison.OrdinalIgnoreCase))
        {
            return ExtractAndValidate(path, packagesRoot ?? AppPaths.PackagesDir);
        }

        return new(false, null, "Formato de fondo web no compatible.");
    }

    public static AwpValidationResult ExtractAndValidate(string awpPath, string packagesRoot)
    {
        var fileInfo = new FileInfo(awpPath);
        if (!fileInfo.Exists)
        {
            return new(false, null, "El paquete .awp no existe.");
        }

        if (fileInfo.Length > MaxArchiveBytes)
        {
            return new(false, null, $"El paquete supera el límite de {MaxArchiveBytes / (1024 * 1024)} MB.");
        }

        string hash;
        try
        {
            hash = ComputeSha256Hex(awpPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(false, null, "No se pudo leer el paquete .awp. Puede que otro programa lo esté usando.");
        }

        var packageId = hash[..16];
        var targetDir = Path.Combine(packagesRoot, packageId);
        var manifestInTarget = Path.Combine(targetDir, "aetherwall.json");

        // Fast path: already safely extracted for this exact archive hash.
        if (File.Exists(manifestInTarget))
        {
            var cached = ValidateExtractedDirectory(targetDir, packageId, hash);
            if (cached.Ok)
            {
                return cached;
            }
        }

        var stagingDir = Path.Combine(packagesRoot, $".staging-{packageId}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingDir);
        try
        {
            using (var archive = ZipFile.OpenRead(awpPath))
            {
                if (archive.Entries.Count == 0)
                {
                    return new(false, null, "El paquete .awp está vacío.");
                }

                if (archive.Entries.Count > MaxFileCount)
                {
                    return new(false, null, $"El paquete contiene demasiados archivos (máximo {MaxFileCount}).");
                }

                var stagingRootFull = Path.GetFullPath(stagingDir);
                if (!stagingRootFull.EndsWith(Path.DirectorySeparatorChar))
                {
                    stagingRootFull += Path.DirectorySeparatorChar;
                }

                long totalExtracted = 0;
                var buffer = new byte[64 * 1024];

                foreach (var entry in archive.Entries)
                {
                    if (!TryValidateEntryPath(entry.FullName, out var relativeNormalized, out var pathError))
                    {
                        return new(false, null, pathError);
                    }

                    // Reject Unix symlink entries (S_IFLNK = 0120000 => 0xA000 in upper 16 bits of ExternalAttributes).
                    var unixMode = (entry.ExternalAttributes >> 16) & 0xF000;
                    if (unixMode == 0xA000)
                    {
                        return new(false, null, $"El paquete contiene un enlace simbólico no permitido («{entry.FullName}»).");
                    }

                    if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                    {
                        continue; // directory entry
                    }

                    var destPath = Path.GetFullPath(Path.Combine(stagingDir, relativeNormalized));
                    if (!destPath.StartsWith(stagingRootFull, StringComparison.OrdinalIgnoreCase))
                    {
                        return new(false, null, $"Ruta fuera del paquete detectada («{entry.FullName}»).");
                    }

                    // Pre-check declared uncompressed size and ratio (still enforced while streaming!).
                    if (entry.Length > MaxExtractedBytes || totalExtracted + entry.Length > MaxExtractedBytes)
                    {
                        return new(false, null, $"El contenido descomprimido supera el límite de {MaxExtractedBytes / (1024 * 1024)} MB.");
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                    long entryBytes = 0;
                    using (var src = entry.Open())
                    using (var dst = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        int read;
                        while ((read = src.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            entryBytes += read;
                            totalExtracted += read;
                            if (totalExtracted > MaxExtractedBytes)
                            {
                                return new(false, null, "Bomba de descompresión detectada: tamaño descomprimido excedido.");
                            }

                            if (entryBytes >= RatioCheckMinBytes && entry.CompressedLength > 0
                                && (double)entryBytes / entry.CompressedLength > MaxCompressionRatio)
                            {
                                return new(false, null, "Bomba de descompresión detectada: ratio de compresión excesivo.");
                            }

                            dst.Write(buffer, 0, read);
                        }
                    }
                }
            }

            var validation = ValidateExtractedDirectory(stagingDir, packageId, hash);
            if (!validation.Ok)
            {
                return validation;
            }

            if (Directory.Exists(targetDir))
            {
                Directory.Delete(targetDir, recursive: true);
            }

            Directory.CreateDirectory(packagesRoot);
            Directory.Move(stagingDir, targetDir);
            return ValidateExtractedDirectory(targetDir, packageId, hash);
        }
        catch (InvalidDataException)
        {
            return new(false, null, "El archivo .awp no es un paquete ZIP válido o está dañado.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(false, null, $"Error al extraer el paquete .awp: {ex.Message}");
        }
        finally
        {
            if (Directory.Exists(stagingDir))
            {
                try
                {
                    Directory.Delete(stagingDir, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
    }

    private static AwpValidationResult ValidateExtractedDirectory(string rootDir, string fallbackId, string contentHash)
    {
        var manifestPath = Path.Combine(rootDir, "aetherwall.json");
        if (!File.Exists(manifestPath))
        {
            return new(false, null, "Falta el manifiesto aetherwall.json en el paquete .awp.");
        }

        WebManifest? manifest;
        try
        {
            using var stream = File.OpenRead(manifestPath);
            manifest = JsonSerializer.Deserialize(stream, CoreJsonContext.Default.WebManifest);
        }
        catch (JsonException)
        {
            return new(false, null, "El archivo aetherwall.json tiene un JSON inválido.");
        }

        if (manifest is null)
        {
            return new(false, null, "El manifiesto aetherwall.json está vacío.");
        }

        if (manifest.Schema != WebManifest.SupportedSchema)
        {
            return new(false, null, $"Versión de esquema de manifiesto no soportada ({manifest.Schema}).");
        }

        if (!string.Equals(manifest.Type, "web", StringComparison.OrdinalIgnoreCase))
        {
            return new(false, null, $"Tipo de paquete no soportado para fondo web («{manifest.Type}»).");
        }

        if (!TryValidateEntryPath(manifest.Entry, out var entryRel, out var entryErr))
        {
            return new(false, null, $"Ruta de entrada inválida en aetherwall.json: {entryErr}");
        }

        var rootFull = Path.GetFullPath(rootDir);
        if (!rootFull.EndsWith(Path.DirectorySeparatorChar))
        {
            rootFull += Path.DirectorySeparatorChar;
        }

        var entryFull = Path.GetFullPath(Path.Combine(rootDir, entryRel));
        if (!entryFull.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) || !File.Exists(entryFull))
        {
            return new(false, null, $"No se encuentra el archivo de entrada «{manifest.Entry}» dentro del paquete.");
        }

        manifest.Permissions ??= [];
        foreach (var permission in manifest.Permissions)
        {
            if (!WebPermissions.IsValid(permission, out var permErr))
            {
                return new(false, null, $"Permiso no válido en el manifiesto: {permErr}");
            }
        }

        string? previewFull = null;
        if (!string.IsNullOrWhiteSpace(manifest.Preview)
            && TryValidateEntryPath(manifest.Preview, out var previewRel, out _))
        {
            var candidate = Path.GetFullPath(Path.Combine(rootDir, previewRel));
            if (candidate.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) && File.Exists(candidate))
            {
                previewFull = candidate;
            }
        }

        // El id acaba en rutas de disco (datos de WebView2 y logs): solo se acepta si es inofensivo.
        var id = IsSafeId(manifest.Id?.Trim()) ? manifest.Id!.Trim() : fallbackId;
        return new(true, new ResolvedWebWallpaper(id, rootDir, entryRel.Replace('\\', '/'), previewFull, manifest, contentHash), null);
    }

    /// <summary>Letras, números, guion y guion bajo; sin nombres reservados de Windows.</summary>
    public static bool IsSafeId(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 64)
        {
            return false;
        }

        foreach (var c in id)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_'))
            {
                return false;
            }
        }

        var upper = id.ToUpperInvariant();
        return upper is not ("CON" or "PRN" or "AUX" or "NUL")
            && !(upper.Length == 4 && (upper.StartsWith("COM", StringComparison.Ordinal) || upper.StartsWith("LPT", StringComparison.Ordinal))
                && char.IsAsciiDigit(upper[3]));
    }

    /// <summary>Huella SHA-256 del archivo, o null si no se puede leer.</summary>
    public static string? TryGetContentHash(string path)
    {
        try
        {
            return ComputeSha256Hex(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Un .html suelto se copia solo a su propia carpeta: así la página no puede leer el resto
    /// de la carpeta donde estaba (por ejemplo, Descargas). Para usar varios archivos está .awp.
    /// </summary>
    private static AwpValidationResult ResolveLooseHtml(string htmlPath, string packagesRoot)
    {
        var fileName = Path.GetFileName(htmlPath);
        if (string.IsNullOrEmpty(fileName))
        {
            return new(false, null, "Ruta de archivo HTML inválida.");
        }

        try
        {
            if (new FileInfo(htmlPath).Length > MaxArchiveBytes)
            {
                return new(false, null, $"La página supera el límite de {MaxArchiveBytes / (1024 * 1024)} MB.");
            }

            var bytes = File.ReadAllBytes(htmlPath);
            var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            var id = hash[..16];
            var dir = Path.Combine(packagesRoot, "html-" + id);
            var copy = Path.Combine(dir, "index.html");
            Directory.CreateDirectory(dir);
            if (!File.Exists(copy) || ComputeSha256Hex(copy) != hash)
            {
                File.WriteAllBytes(copy, bytes);
            }

            var manifest = new WebManifest
            {
                Id = id,
                Title = Path.GetFileNameWithoutExtension(fileName),
                Entry = "index.html",
                Permissions = [WebPermissions.Audio],
            };
            return new(true, new ResolvedWebWallpaper(id, dir, "index.html", null, manifest, hash), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(false, null, $"No se puede leer «{fileName}»: {ex.Message}");
        }
    }

    internal static bool TryValidateEntryPath(string? rawPath, out string normalized, out string? error)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            error = "Ruta vacía.";
            return false;
        }

        if (rawPath.Contains('\0'))
        {
            error = "Caracter nulo en ruta.";
            return false;
        }

        // Reject Windows drive letters and Alternate Data Streams (e.g. "file.html:stream").
        if (rawPath.Contains(':'))
        {
            error = $"Ruta con ':' o flujo alternativo no permitido («{rawPath}»).";
            return false;
        }

        if (rawPath.StartsWith('/') || rawPath.StartsWith('\\'))
        {
            error = $"Ruta absoluta no permitida («{rawPath}»).";
            return false;
        }

        var segments = rawPath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var seg in segments)
        {
            if (seg is "." or "..")
            {
                error = $"Recorrido de directorios ('..') no permitido («{rawPath}»).";
                return false;
            }
        }

        normalized = Path.Combine(segments);
        error = null;
        return true;
    }

    private static string ComputeSha256Hex(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var hash = SHA256.HashData(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
