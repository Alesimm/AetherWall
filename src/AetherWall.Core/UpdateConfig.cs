using System.Globalization;
using System.Reflection;

namespace AetherWall.Core;

public enum UpdateSourceKind
{
    GitHub,
    Url,
    LocalDirectory,
}

/// <summary>Resolved update feed configuration for Velopack (ADR-0007).</summary>
public sealed record UpdateFeedSpec(
    UpdateSourceKind Kind,
    string Location,
    string? AccessToken,
    bool IncludePrereleases);

/// <summary>Pure, Win32-free update feed resolution and version formatting helpers.</summary>
public static class UpdateConfig
{
    public const string DefaultRepositoryUrl = "https://github.com/Alesimm/AetherWall";
    public const string UpdateUrlEnvVar = "AETHERWALL_UPDATE_URL";
    public const string GitHubTokenEnvVar = "AETHERWALL_GITHUB_TOKEN";

    /// <summary>
    /// Resolves where to check for Velopack updates:
    /// 1) <c>AETHERWALL_UPDATE_URL</c> if set (HTTP/HTTPS URL or local directory path — useful for testing and mirrors).
    /// 2) GitHub Releases for <see cref="DefaultRepositoryUrl"/> (optionally authenticated with <c>AETHERWALL_GITHUB_TOKEN</c>).
    /// </summary>
    public static UpdateFeedSpec Resolve(Func<string, string?>? getEnv = null, bool includePrereleases = false)
    {
        var read = getEnv ?? Environment.GetEnvironmentVariable;
        var overrideUrl = read(UpdateUrlEnvVar)?.Trim();
        if (!string.IsNullOrEmpty(overrideUrl))
        {
            if (Uri.TryCreate(overrideUrl, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                return new UpdateFeedSpec(UpdateSourceKind.Url, overrideUrl, null, includePrereleases);
            }

            return new UpdateFeedSpec(UpdateSourceKind.LocalDirectory, overrideUrl, null, includePrereleases);
        }

        var token = read(GitHubTokenEnvVar)?.Trim();
        if (string.IsNullOrEmpty(token))
        {
            token = null;
        }

        return new UpdateFeedSpec(UpdateSourceKind.GitHub, DefaultRepositoryUrl, token, includePrereleases);
    }

    /// <summary>
    /// Formats a clean user-facing version label (e.g. "v0.1.0-alpha"), stripping any "+gitsha" metadata
    /// appended by SourceLink / the .NET SDK.
    /// </summary>
    public static string FormatDisplayVersion(string? informationalVersion, Version? assemblyVersion = null)
    {
        if (!string.IsNullOrWhiteSpace(informationalVersion))
        {
            var plus = informationalVersion.IndexOf('+', StringComparison.Ordinal);
            var clean = (plus >= 0 ? informationalVersion[..plus] : informationalVersion).Trim();
            if (clean.Length > 0)
            {
                return clean.StartsWith('v') || clean.StartsWith('V') ? clean : "v" + clean;
            }
        }

        if (assemblyVersion is not null)
        {
            return "v" + assemblyVersion.ToString(3);
        }

        return "v0.0.0";
    }

    public static string CurrentDisplayVersion(Assembly assembly)
    {
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return FormatDisplayVersion(info, assembly.GetName().Version);
    }

    /// <summary>
    /// Compares two SemVer-like tags/versions (with optional leading 'v', prerelease suffix, and '+sha' metadata).
    /// Returns true when <paramref name="candidate"/> is strictly newer than <paramref name="current"/>.
    /// </summary>
    public static bool IsNewerVersion(string? candidate, string? current)
    {
        if (!TryParseSemVer(candidate, out var cMajor, out var cMinor, out var cPatch, out var cPre)
            || !TryParseSemVer(current, out var curMajor, out var curMinor, out var curPatch, out var curPre))
        {
            return false;
        }

        if (cMajor != curMajor)
        {
            return cMajor > curMajor;
        }

        if (cMinor != curMinor)
        {
            return cMinor > curMinor;
        }

        if (cPatch != curPatch)
        {
            return cPatch > curPatch;
        }

        // Release (no prerelease) > prerelease for the same major.minor.patch.
        if (string.IsNullOrEmpty(cPre) && !string.IsNullOrEmpty(curPre))
        {
            return true;
        }

        if (!string.IsNullOrEmpty(cPre) && string.IsNullOrEmpty(curPre))
        {
            return false;
        }

        return ComparePrerelease(cPre, curPre) > 0;
    }

    /// <summary>Regla de SemVer: se compara parte a parte y los números como números (alpha.10 va después de alpha.9).</summary>
    private static int ComparePrerelease(string a, string b)
    {
        var left = a.Split('.');
        var right = b.Split('.');
        for (var i = 0; i < Math.Min(left.Length, right.Length); i++)
        {
            var leftIsNumber = ulong.TryParse(left[i], NumberStyles.None, CultureInfo.InvariantCulture, out var x);
            var rightIsNumber = ulong.TryParse(right[i], NumberStyles.None, CultureInfo.InvariantCulture, out var y);
            var order = (leftIsNumber, rightIsNumber) switch
            {
                (true, true) => x.CompareTo(y),
                (true, false) => -1,
                (false, true) => 1,
                _ => string.Compare(left[i], right[i], StringComparison.OrdinalIgnoreCase),
            };
            if (order != 0)
            {
                return order;
            }
        }

        return left.Length.CompareTo(right.Length);
    }

    private static bool TryParseSemVer(string? raw, out int major, out int minor, out int patch, out string prerelease)
    {
        major = minor = patch = 0;
        prerelease = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var s = raw.Trim();
        if (s.StartsWith('v') || s.StartsWith('V'))
        {
            s = s[1..];
        }

        var plus = s.IndexOf('+', StringComparison.Ordinal);
        if (plus >= 0)
        {
            s = s[..plus];
        }

        var dash = s.IndexOf('-', StringComparison.Ordinal);
        if (dash >= 0)
        {
            prerelease = s[(dash + 1)..];
            s = s[..dash];
        }

        var parts = s.Split('.');
        if (parts.Length < 2
            || !int.TryParse(parts[0], System.Globalization.CultureInfo.InvariantCulture, out major)
            || !int.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out minor))
        {
            return false;
        }

        if (parts.Length >= 3 && !int.TryParse(parts[2], System.Globalization.CultureInfo.InvariantCulture, out patch))
        {
            return false;
        }

        return true;
    }
}
