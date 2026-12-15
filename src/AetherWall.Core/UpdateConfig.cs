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
    public static UpdateFeedSpec Resolve(Func<string, string?>? getEnv = null, bool includePrereleases = true)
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
}
