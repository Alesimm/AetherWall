using System.Text;

namespace AetherWall.Core;

/// <summary>Manifest stored as aetherwall.json inside an .awp web wallpaper package.</summary>
public sealed class WebManifest
{
    public const int SupportedSchema = 1;

    public int Schema { get; set; } = SupportedSchema;

    public string Id { get; set; } = string.Empty;

    public string Type { get; set; } = "web";

    public string Title { get; set; } = string.Empty;

    public string Author { get; set; } = string.Empty;

    public string Entry { get; set; } = "index.html";

    public string? Preview { get; set; }

    public List<string> Permissions { get; set; } = [];
}

/// <summary>Strict validation for web wallpaper permission strings (docs/SECURITY.md).</summary>
public static class WebPermissions
{
    public const string Audio = "audio";
    public const string InputMouse = "input:mouse";
    public const string NetworkPrefix = "network:https://";

    public static bool IsValid(string? permission, out string? error)
    {
        if (string.IsNullOrWhiteSpace(permission))
        {
            error = "Empty permission entry.";
            return false;
        }

        if (permission is Audio or InputMouse)
        {
            error = null;
            return true;
        }

        if (permission.StartsWith(NetworkPrefix, StringComparison.Ordinal))
        {
            var host = permission[NetworkPrefix.Length..];
            if (host.Length == 0 || host.Contains('*') || host.Contains('/') || host.Contains(':') || host.Contains('?') || host.Contains('#'))
            {
                error = $"Invalid network host in permission '{permission}'.";
                return false;
            }

            if (Uri.CheckHostName(host) is UriHostNameType.Dns or UriHostNameType.IPv4)
            {
                error = null;
                return true;
            }

            error = $"Invalid host name '{host}' in permission '{permission}'.";
            return false;
        }

        error = $"Unsupported or disallowed permission '{permission}'.";
        return false;
    }

    public static IReadOnlyList<string> ExtractApprovedHttpsHosts(IEnumerable<string> permissions)
    {
        var hosts = new List<string>();
        foreach (var p in permissions)
        {
            if (p.StartsWith(NetworkPrefix, StringComparison.Ordinal) && IsValid(p, out _))
            {
                hosts.Add(p[NetworkPrefix.Length..].ToLowerInvariant());
            }
        }

        return hosts;
    }

    public static string DescribeForUser(IReadOnlyList<string> permissions)
    {
        if (permissions.Count == 0)
        {
            return "Ningún permiso especial (sin acceso a Internet ni a dispositivos).";
        }

        var lines = new List<string>();
        foreach (var p in permissions)
        {
            if (p == Audio)
            {
                lines.Add("• Reproducir audio");
            }
            else if (p == InputMouse)
            {
                lines.Add("• Reaccionar al movimiento del ratón");
            }
            else if (p.StartsWith(NetworkPrefix, StringComparison.Ordinal))
            {
                lines.Add($"• Acceso de red HTTPS solo a: {p[NetworkPrefix.Length..]}");
            }
        }

        return string.Join(Environment.NewLine, lines);
    }
}

/// <summary>
/// Pure, testable security rules enforced by WebHost on every navigation and subresource request
/// (docs/SECURITY.md &amp; docs/THREAT_MODEL.md).
/// </summary>
public static class WebSecurityPolicy
{
    public const string VirtualHostSuffix = ".wallpaper.aetherwall.local";

    public static string VirtualHostFor(string packageId)
    {
        var sb = new StringBuilder(packageId.Length);
        foreach (var c in packageId)
        {
            if (char.IsAsciiLetterOrDigit(c) || c == '-')
            {
                sb.Append(char.ToLowerInvariant(c));
            }
        }

        var label = sb.Length > 0 ? sb.ToString() : "local";
        if (label.Length > 48)
        {
            label = label[..48];
        }

        return label + VirtualHostSuffix;
    }

    /// <summary>
    /// Top-level navigations may only stay within the wallpaper's virtual HTTPS origin.
    /// External URLs, file://, http://, javascript: and data: top-level navigations are blocked.
    /// </summary>
    public static bool IsNavigationAllowed(Uri target, string virtualHost) =>
        target.IsAbsoluteUri
        && string.Equals(target.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
        && string.Equals(target.Host, virtualHost, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Subresource requests (fetch/XHR/images/scripts) are allowed only for the virtual origin,
    /// inline data:/blob: URLs, or exact HTTPS hosts explicitly declared and approved by the user.
    /// </summary>
    public static bool IsResourceRequestAllowed(Uri target, string virtualHost, IReadOnlyList<string> approvedPermissions)
    {
        if (!target.IsAbsoluteUri)
        {
            return false;
        }

        if (string.Equals(target.Scheme, "data", StringComparison.OrdinalIgnoreCase)
            || string.Equals(target.Scheme, "blob", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.Equals(target.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.Equals(target.Host, virtualHost, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (var host in WebPermissions.ExtractApprovedHttpsHosts(approvedPermissions))
        {
            if (string.Equals(target.Host, host, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static string BuildCspHeader(string virtualHost, IReadOnlyList<string> approvedPermissions)
    {
        var allowedHosts = WebPermissions.ExtractApprovedHttpsHosts(approvedPermissions)
            .Select(h => $"https://{h}")
            .ToList();
        var extra = allowedHosts.Count > 0 ? " " + string.Join(' ', allowedHosts) : string.Empty;
        return $"default-src 'self' https://{virtualHost} data: blob:; " +
               $"script-src 'self' https://{virtualHost} 'unsafe-inline' 'unsafe-eval' blob:; " +
               $"style-src 'self' https://{virtualHost} 'unsafe-inline'; " +
               $"connect-src 'self' https://{virtualHost}{extra}; " +
               $"img-src 'self' https://{virtualHost} data: blob:{extra}; " +
               $"media-src 'self' https://{virtualHost} data: blob:{extra}; " +
               "frame-ancestors 'none'; object-src 'none';";
    }
}
