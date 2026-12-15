using System.Text.Json;

namespace PadCast.Core;

public sealed record ReleaseInfo(Version Version, string Tag, string Url, string Notes);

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
            return new ReleaseInfo(version, tag!, IsOwnReleaseUrl(url) ? url! : ReleasesPage, body ?? "");
        }
        catch (JsonException)
        {
            return null;
        }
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
