using System.Net.Http;
using System.Net.Http.Headers;
using PadCast.Core;

namespace PadCast.Services;

/// <summary>Asks GitHub for the latest release. Only reads; installing is <see cref="UpdateInstaller"/>.</summary>
public static class UpdateChecker
{
    public static async Task<ReleaseInfo?> GetLatestAsync(Version current)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PadCast", current.ToString(3)));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        var json = await http.GetStringAsync(AppUpdate.LatestReleaseApi).ConfigureAwait(false);
        return AppUpdate.ParseRelease(json);
    }
}

public enum UpdateOutcome { UpToDate, Available, Failed }

/// <summary>
/// What "Check now" found. <paramref name="Url"/> is the release page when there is something new;
/// <paramref name="CanInstall"/> says whether PadCast can install it itself.
/// </summary>
public sealed record UpdateCheckResult(UpdateOutcome Outcome, string Text, string? Url = null, bool CanInstall = false);
