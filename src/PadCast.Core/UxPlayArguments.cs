using System.Text;
using System.Text.RegularExpressions;

namespace PadCast.Core;

/// <summary>
/// Turns <see cref="ReceiverSettings"/> into a UxPlay command line.
/// Returns a list of separate arguments, so paths with spaces need no manual quoting
/// (use ProcessStartInfo.ArgumentList).
/// </summary>
public static class UxPlayArguments
{
    public sealed record Resolution(int Width, int Height, int Fps, bool Hevc);

    public static Resolution ResolveQuality(ReceiverSettings s) => s.Quality switch
    {
        QualityPreset.Standard => new Resolution(1920, 1080, 60, false),
        QualityPreset.High => new Resolution(2560, 1440, 60, true),
        // iPad Air 13" (M3) panel is 2732x2048. The height is what the client looks at.
        QualityPreset.Native => new Resolution(2732, 2048, 60, true),
        _ => new Resolution(s.CustomWidth, s.CustomHeight, s.CustomFps, s.CustomHevc),
    };

    /// <summary>Checks settings and returns a list of problems (empty = OK).</summary>
    public static IReadOnlyList<string> Validate(ReceiverSettings s)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(s.DeviceName))
            errors.Add("The device name can't be empty.");

        var r = ResolveQuality(s);
        if (r.Width is < 320 or > 9999 || r.Height is < 240 or > 9999)
            errors.Add("Resolution must be between 320x240 and 9999x9999.");
        if (r.Fps is < 1 or > 255)
            errors.Add("Frame rate must be between 1 and 255.");

        if (!string.IsNullOrEmpty(s.Pin) && !IsValidPin(s.Pin))
            errors.Add("The PIN must be exactly 4 digits between 0001 and 9999.");

        if (s.RecordToMp4 && string.IsNullOrWhiteSpace(s.RecordingFolder))
            errors.Add("Choose a folder for recordings.");

        if (s.ObsRtpOutput && s.ObsRtpPort is < 1024 or > 65535)
            errors.Add("The OBS port must be between 1024 and 65535.");

        return errors;
    }

    public static bool IsValidPin(string pin) =>
        Regex.IsMatch(pin, "^[0-9]{4}$") && pin != "0000";

    /// <param name="now">Used for the recording file name.</param>
    /// <param name="coverArtFile">Where UxPlay writes cover art (music mode), or null.</param>
    /// <param name="metadataFile">Where UxPlay writes song info (music mode), or null.</param>
    public static List<string> Build(ReceiverSettings s, DateTime now,
        string? coverArtFile = null, string? metadataFile = null)
    {
        var args = new List<string> { "-n", s.DeviceName.Trim() };
        if (s.HideHostName) args.Add("-nh");

        var r = ResolveQuality(s);
        if (r.Hevc) args.Add("-h265");
        args.Add("-s");
        args.Add($"{r.Width}x{r.Height}@{r.Fps}");
        args.Add("-fps");
        args.Add(r.Fps.ToString());

        if (s.LowLatency)
        {
            args.Add("-vsync");
            args.Add("no");
        }

        args.Add("-as");
        args.Add(s.AudioEnabled ? "wasapisink" : "0");

        if (s.ObsRtpOutput)
        {
            args.Add("-vrtp");
            args.Add($"config-interval=1 ! udpsink host=127.0.0.1 port={s.ObsRtpPort}");
        }
        else
        {
            switch (s.VideoSink)
            {
                case VideoSink.D3D12:
                    args.Add("-vs");
                    args.Add("d3d12videosink");
                    break;
                case VideoSink.D3D11:
                    args.Add("-vs");
                    args.Add("d3d11videosink");
                    break;
            }
        }

        if (s.FixedPorts) args.Add("-p");

        if (!string.IsNullOrEmpty(s.Pin))
        {
            args.Add("-pin");
            args.Add(s.Pin);
        }

        // Who may connect. Invalid IDs (hand-edited settings) are skipped, never passed on.
        if (s.AskBeforeNewDevices) args.Add("-restrict");
        foreach (var d in s.AllowedDevices.Where(d => DeviceAccess.IsValidId(d.Id)))
        {
            args.Add("-allow");
            args.Add(d.Id);
        }
        foreach (var d in s.BlockedDevices.Where(d => DeviceAccess.IsValidId(d.Id)))
        {
            args.Add("-block");
            args.Add(d.Id);
        }

        if (s.RecordToMp4)
        {
            args.Add("-mp4");
            args.Add(Path.Combine(s.RecordingFolder, $"PadCast_{now:yyyy-MM-dd_HH-mm-ss}"));
        }

        if (s.Rotation != VideoRotation.None)
        {
            args.Add("-r");
            args.Add(s.Rotation == VideoRotation.Left ? "L" : "R");
        }
        if (s.Flip != VideoFlip.None)
        {
            args.Add("-f");
            args.Add(s.Flip switch { VideoFlip.Horizontal => "H", VideoFlip.Vertical => "V", _ => "I" });
        }

        if (s.MusicMode && s.AudioEnabled && coverArtFile != null && metadataFile != null)
        {
            args.Add("-ca");
            args.Add(coverArtFile);
            args.Add("-md");
            args.Add(metadataFile);
        }

        if (s.ShowStreamStats) args.Add("-FPSdata");

        // Videos from apps (YouTube) are downloaded and shown by the PC; not with the OBS output, which has no player.
        if (s.AirPlayVideo && !s.ObsRtpOutput)
        {
            args.Add("-hls");
            args.Add("-lang");
            args.Add(VideoLanguages(System.Globalization.CultureInfo.CurrentUICulture));
        }

        args.AddRange(SplitCommandLine(s.ExtraArguments));
        return args;
    }

    /// <summary>
    /// Preferred audio languages for YouTube videos that have several (AI dubbing): "de-DE:de:en" for German Windows.
    /// UxPlay reads $LANG otherwise, which Windows doesn't set. Original-language tracks still win when nothing matches.
    /// </summary>
    public static string VideoLanguages(System.Globalization.CultureInfo culture)
    {
        var list = new List<string>();
        void Add(string code) { if (code.Length > 0 && !list.Contains(code, StringComparer.OrdinalIgnoreCase)) list.Add(code); }
        if (!string.IsNullOrEmpty(culture.Name))
        {
            Add(culture.Name);
            Add(culture.TwoLetterISOLanguageName);
        }
        Add("en");
        return string.Join(':', list);
    }

    /// <summary>The OBS "GStreamer Source" pipeline matching the RTP output.</summary>
    public static string ObsPipeline(ReceiverSettings s)
    {
        var codec = ResolveQuality(s).Hevc ? "265" : "264";
        return $"udpsrc port={s.ObsRtpPort} ! application/x-rtp,media=video,encoding-name=H{codec},payload=96 " +
               $"! rtph{codec}depay ! decodebin ! videoconvert ! video.";
    }

    /// <summary>Formats the arguments as one string, only for showing in the log.</summary>
    public static string ToDisplayString(IEnumerable<string> args) =>
        string.Join(' ', args.Select(a => a.Length == 0 || a.Any(char.IsWhiteSpace) ? $"\"{a}\"" : a));

    /// <summary>Splits a string like a shell would: spaces separate, double quotes group.</summary>
    public static List<string> SplitCommandLine(string? text)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return result;

        var current = new StringBuilder();
        bool inQuotes = false, hasToken = false;
        foreach (var c in text)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
                hasToken = true;
            }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (hasToken) result.Add(current.ToString());
                current.Clear();
                hasToken = false;
            }
            else
            {
                current.Append(c);
                hasToken = true;
            }
        }
        if (hasToken) result.Add(current.ToString());
        return result;
    }
}
