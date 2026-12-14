using System.Text.Json;
using System.Text.Json.Serialization;

namespace PadCast.Core;

public enum QualityPreset
{
    /// <summary>1080p H.264 at 60 fps. Works on any network.</summary>
    Standard,
    /// <summary>1440p HEVC at 60 fps. Good Wi-Fi 5/6 or Ethernet.</summary>
    High,
    /// <summary>Native iPad Air 13" height (2048) HEVC at 60 fps. Ethernet recommended.</summary>
    Native,
    /// <summary>Use the custom width/height/fps/HEVC values.</summary>
    Custom,
}

public enum VideoSink
{
    D3D12,
    D3D11,
    Auto,
}

public sealed class ReceiverSettings
{
    /// <summary>Full path to uxplay.exe. Empty means auto-detect.</summary>
    public string UxPlayPath { get; set; } = "";

    /// <summary>Name shown on the iPad in Screen Mirroring.</summary>
    public string DeviceName { get; set; } = "PadCast";

    /// <summary>Don't append "@hostname" to the name.</summary>
    public bool HideHostName { get; set; } = true;

    public QualityPreset Quality { get; set; } = QualityPreset.High;

    public int CustomWidth { get; set; } = 2560;
    public int CustomHeight { get; set; } = 1920;
    public int CustomFps { get; set; } = 60;
    public bool CustomHevc { get; set; } = true;

    public bool AudioEnabled { get; set; } = true;

    /// <summary>Playback volume of the iPad's audio on this PC, 0–100 (applied live, no restart).</summary>
    public int Volume { get; set; } = 100;

    public bool Muted { get; set; }

    /// <summary>Turns off A/V timestamp sync (-vsync no): lower latency, no dropped frames.</summary>
    public bool LowLatency { get; set; } = true;

    public VideoSink VideoSink { get; set; } = VideoSink.D3D12;

    /// <summary>Use the fixed "legacy" AirPlay ports so one firewall rule covers everything.</summary>
    public bool FixedPorts { get; set; } = true;

    /// <summary>Optional 4-digit PIN the iPad must enter on first connect. Empty = no PIN.</summary>
    public string Pin { get; set; } = "";

    public bool RecordToMp4 { get; set; }
    public string RecordingFolder { get; set; } = "";

    /// <summary>Send decoded video to OBS as RTP instead of showing it (needs the obs-gstreamer plugin).</summary>
    public bool ObsRtpOutput { get; set; }
    public int ObsRtpPort { get; set; } = 5000;

    /// <summary>Show the client's once-per-second streaming stats in the log.</summary>
    public bool ShowStreamStats { get; set; }

    /// <summary>Embed the UxPlay video window inside the PadCast window.</summary>
    public bool EmbedVideo { get; set; } = true;

    /// <summary>uxplay.exe path PadCast last offered (or added) a firewall rule for, so it asks only once.</summary>
    public string FirewallPromptedFor { get; set; } = "";

    /// <summary>Extra raw arguments appended at the end, for advanced users.</summary>
    public string ExtraArguments { get; set; } = "";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static ReceiverSettings Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                return JsonSerializer.Deserialize<ReceiverSettings>(File.ReadAllText(path), JsonOptions)
                       ?? new ReceiverSettings();
            }
        }
        catch (JsonException)
        {
            // Corrupt settings file: fall back to defaults rather than crash.
        }
        return new ReceiverSettings();
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
    }

    public ReceiverSettings Clone() =>
        JsonSerializer.Deserialize<ReceiverSettings>(JsonSerializer.Serialize(this, JsonOptions), JsonOptions)!;
}
