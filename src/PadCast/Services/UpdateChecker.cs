using System.Net.Http;
using System.Net.Http.Headers;
using PadCast.Core;

namespace PadCast.Services;

/// <summary>Asks GitHub for the latest release. Only reads; never downloads or installs anything.</summary>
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
