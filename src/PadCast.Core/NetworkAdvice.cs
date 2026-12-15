namespace PadCast.Core;

public enum LinkKind { None, Ethernet, WiFi, Other }

/// <summary>How this PC is on the network. Speeds in Mbit/s; signal 0–100 as Windows reports it.</summary>
public sealed record LinkInfo(
    LinkKind Kind,
    double SpeedMbps = 0,
    double? BandGHz = null,
    int? SignalPercent = null);

public enum LinkRating { Good, Fair, Poor }

public sealed record LinkAdvice(LinkRating Rating, string Summary, string? Advice);

/// <summary>
/// Rates the PC's own network link for the chosen quality. It can't see the iPad's Wi-Fi,
/// so it only flags what is on this side: 2.4 GHz, weak signal, slow links.
/// </summary>
public static class NetworkAdvice
{
    /// <summary>
    /// Roughly what the video needs, in Mbit/s. AirPlay screen mirroring adapts, but these are
    /// typical peaks for busy content.
    /// </summary>
    public static double NeededMbps(QualityPreset preset, int customHeight = 1080) => preset switch
    {
        QualityPreset.Standard => 15,
        QualityPreset.High => 30,
        QualityPreset.Native => 45,
        _ => customHeight <= 1080 ? 15 : customHeight <= 1440 ? 30 : 45,
    };

    public static LinkAdvice Assess(LinkInfo? link, QualityPreset preset, int customHeight = 1080)
    {
        var need = NeededMbps(preset, customHeight);
        var lower = preset != QualityPreset.Standard
            ? " Or choose Standard quality."
            : "";

        if (link == null || link.Kind == LinkKind.None)
            return new(LinkRating.Poor, "Not connected to a network",
                "Connect this PC to the same network as your iPad.");

        if (link.Kind == LinkKind.Ethernet)
        {
            var speed = FormatSpeed(link.SpeedMbps);
            // Wired is the best case; only a broken or old link (10/100) is worth a word.
            if (link.SpeedMbps > 0 && link.SpeedMbps < need * 2)
                return new(LinkRating.Poor, $"Ethernet, {speed}",
                    "The cable link is very slow. Try another cable or port." + lower);
            if (link.SpeedMbps > 0 && link.SpeedMbps < 1000 && preset != QualityPreset.Standard)
                return new(LinkRating.Fair, $"Ethernet, {speed}",
                    "Fine for most things. A gigabit port or cable gives more headroom.");
            return new(LinkRating.Good, link.SpeedMbps > 0 ? $"Ethernet, {speed}" : "Ethernet", null);
        }

        if (link.Kind == LinkKind.WiFi)
        {
            var band = link.BandGHz switch
            {
                null => "Wi-Fi",
                < 3 => "Wi-Fi 2.4 GHz",
                < 5.9 => "Wi-Fi 5 GHz",
                _ => "Wi-Fi 6 GHz",
            };
            var signal = link.SignalPercent switch
            {
                null => "",
                >= 70 => ", strong signal",
                >= 45 => ", fair signal",
                _ => ", weak signal",
            };
            var summary = band + signal;

            if (link.SignalPercent is < 45)
                return new(LinkRating.Poor, summary,
                    "Move the PC closer to the router or use an Ethernet cable." + lower);
            // Wi-Fi delivers about half its link rate, and the stream crosses the air twice
            // when the iPad is on Wi-Fi too. So the link should be about four times the stream.
            if (link.SpeedMbps > 0 && link.SpeedMbps < need * 2)
                return new(LinkRating.Poor, summary,
                    $"The Wi-Fi link is slow ({FormatSpeed(link.SpeedMbps)}). Use Ethernet or 5\u00A0GHz Wi-Fi." + lower);
            if (link.BandGHz is < 3)
                return new(preset == QualityPreset.Standard ? LinkRating.Fair : LinkRating.Poor, summary,
                    "2.4\u00A0GHz is often crowded and can stutter. Use 5\u00A0GHz Wi-Fi or an Ethernet cable.");
            if (link.SignalPercent is < 70 || (link.SpeedMbps > 0 && link.SpeedMbps < need * 4))
                return new(LinkRating.Fair, summary,
                    "Should work. If the picture stutters, an Ethernet cable helps most.");
            return new(LinkRating.Good, summary, null);
        }

        return new(LinkRating.Fair, "Other network",
            "VPNs and virtual adapters can block or slow AirPlay.");
    }

    public static string FormatSpeed(double mbps) =>
        mbps >= 1000 ? $"{mbps / 1000:0.#} Gbit/s" : $"{mbps:0} Mbit/s";
}
