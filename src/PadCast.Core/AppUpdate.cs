using System.Text.Json;

namespace PadCast.Core;

public sealed record ReleaseInfo(Version Version, string Tag, string Url, string Notes, UpdatePackage? Package = null);

/// <summary>The release's zip and its .sha256 file, both checked to be PadCast's own release downloads.</summary>
public sealed record UpdatePackage(string Name, string Url, long Size, string ChecksumUrl);

public static class AppUpdate
{
    public const string Repo = "sabibytes/PadCast";
    public const string LatestReleaseApi = "https://api.github.com/repos/" + Repo + "/releases/latest";
    public const string ReleasesPage = "https://github.com/" + Repo + "/releases";

    /// <summary>"v0.3.0", "0.3", "0.3.0-beta" → 0.3.0. Null if it isn't a version.</summary>
    public static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim().TrimStart('v', 'V');
        var cut = t.IndexOfAny(new[] { '-', '+', ' ' });
        if (cut >= 0) t = t[..cut];
        if (!Version.TryParse(t, out var v)) return null;
        return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
    }

    /// <summary>Reads GitHub's "latest release" JSON. Null for drafts, prereleases or bad data.</summary>
    public static ReleaseInfo? ParseRelease(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) return null;
            if (root.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True) return null;
            var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
            var version = ParseVersion(tag);
            if (version == null) return null;
            var url = root.TryGetProperty("html_url", out var u) ? u.GetString() : null;
            var body = root.TryGetProperty("body", out var b) ? b.GetString() : null;
            return new ReleaseInfo(version, tag!, IsOwnReleaseUrl(url) ? url! : ReleasesPage, body ?? "",
                FindPackage(root, version, tag!));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The zip every release has: PadCast-0.5.1-win-x64.zip.</summary>
    public static string PackageName(Version version) => $"PadCast-{version.ToString(3)}-win-x64.zip";

    /// <summary>The release's zip and .sha256, or null if either is missing or points anywhere unexpected.</summary>
    private static UpdatePackage? FindPackage(JsonElement root, Version version, string tag)
    {
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
        var name = PackageName(version);
        string? zipUrl = null, sumUrl = null;
        long size = 0;
        foreach (var a in assets.EnumerateArray())
        {
            if (a.ValueKind != JsonValueKind.Object) continue;
            var n = a.TryGetProperty("name", out var nv) && nv.ValueKind == JsonValueKind.String ? nv.GetString() : null;
            var u = a.TryGetProperty("browser_download_url", out var uv) && uv.ValueKind == JsonValueKind.String ? uv.GetString() : null;
            if (n == name && IsOwnDownloadUrl(u, tag, name))
            {
                zipUrl = u;
                size = a.TryGetProperty("size", out var sv) && sv.TryGetInt64(out var l) ? l : 0;
            }
            else if (n == name + ".sha256" && IsOwnDownloadUrl(u, tag, name + ".sha256"))
            {
                sumUrl = u;
            }
        }
        return zipUrl != null && sumUrl != null && size > 0 ? new UpdatePackage(name, zipUrl, size, sumUrl) : null;
    }

    /// <summary>
    /// Updates are only downloaded from this repository's own release files:
    /// https://github.com/sabibytes/PadCast/releases/download/&lt;tag&gt;/&lt;name&gt;.
    /// </summary>
    public static bool IsOwnDownloadUrl(string? url, string tag, string name) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) &&
        u.Scheme == Uri.UriSchemeHttps && u.Host == "github.com" && u.Port == 443 && u.UserInfo.Length == 0 &&
        u.Query.Length == 0 && u.Fragment.Length == 0 &&
        string.Equals(u.AbsolutePath, $"/{Repo}/releases/download/{tag}/{name}", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Reads a .sha256 file ("&lt;64 hex&gt; *&lt;name&gt;") and returns the hash in lower case.
    /// Null unless it is a well-formed SHA-256 for <paramref name="name"/>.
    /// </summary>
    public static string? ParseChecksum(string? text, string name)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var line = text.Trim().Split('\n')[0].Trim();
        var parts = line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
        var hash = parts[0].ToLowerInvariant();
        if (hash.Length != 64 || !hash.All(Uri.IsHexDigit)) return null;
        if (parts.Length == 2 && parts[1].TrimStart('*').Trim() != name) return null;
        return hash;
    }

    /// <summary>
    /// The update banner opens this link in the browser, so only PadCast's own release pages on GitHub
    /// are accepted (HTTPS, exact host, this repository). Anything else falls back to the releases page.
    /// </summary>
    public static bool IsOwnReleaseUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) &&
        u.Scheme == Uri.UriSchemeHttps && u.Host == "github.com" && u.Port == 443 && u.UserInfo.Length == 0 &&
        u.AbsolutePath.StartsWith("/" + Repo + "/releases/", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether to tell the user about <paramref name="latest"/>.</summary>
    public static bool ShouldOffer(ReleaseInfo? latest, Version current, string? skippedVersion)
    {
        if (latest == null || latest.Version <= current) return false;
        var skipped = ParseVersion(skippedVersion);
        return skipped == null || latest.Version != skipped;
    }

    /// <summary>At most one automatic check per 20 hours.</summary>
    public static bool IsCheckDue(DateTime? lastCheckUtc, DateTime nowUtc) =>
        lastCheckUtc == null || nowUtc - lastCheckUtc.Value > TimeSpan.FromHours(20) || lastCheckUtc > nowUtc;
}
