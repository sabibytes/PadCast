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

public enum VideoRotation
{
    None,
    Left,
    Right,
}

public enum VideoFlip
{
    None,
    Horizontal,
    Vertical,
    /// <summary>Upside down (180° turn).</summary>
    Both,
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

    /// <summary>
    /// Play videos the iPad sends with an app's AirPlay button (YouTube) instead of only their sound.
    /// UxPlay's "-hls": the PC downloads the video itself.
    /// </summary>
    public bool AirPlayVideo { get; set; }

    /// <summary>Show live streaming stats (from the client's once-per-second report) above the video.</summary>
    public bool ShowStreamStats { get; set; }

    public VideoRotation Rotation { get; set; }
    public VideoFlip Flip { get; set; }

    /// <summary>
    /// Only devices in <see cref="AllowedDevices"/> may connect; PadCast asks about new ones.
    /// On by default: otherwise anyone on the same network can mirror to this PC.
    /// </summary>
    public bool AskBeforeNewDevices { get; set; } = true;
    public List<KnownDevice> AllowedDevices { get; set; } = new();
    /// <summary>Never allowed, even when <see cref="AskBeforeNewDevices"/> is off.</summary>
    public List<KnownDevice> BlockedDevices { get; set; } = new();

    /// <summary>Show title, artist and cover art when the iPad plays music over AirPlay.</summary>
    public bool MusicMode { get; set; } = true;

    // ---- App (not passed to UxPlay) ----

    /// <summary>Start PadCast when signing in to Windows. Off unless the user turns it on.</summary>
    public bool StartWithWindows { get; set; }

    /// <summary>Start the receiver as soon as PadCast opens.</summary>
    public bool StartReceiverOnLaunch { get; set; }

    /// <summary>Look for a new release on GitHub (about once a day). Never installs anything by itself.</summary>
    public bool CheckForUpdates { get; set; } = true;
    public DateTime? LastUpdateCheckUtc { get; set; }
    /// <summary>A release the user chose to skip, e.g. "0.4.0".</summary>
    public string SkippedVersion { get; set; } = "";

    /// <summary>Play the Windows connect / disconnect sounds when an iPad connects or leaves.</summary>
    public bool ConnectSound { get; set; } = true;

    /// <summary>Custom shortcuts by <see cref="HotkeyAction"/> name. An empty value means unbound.</summary>
    public Dictionary<string, string> KeyBindings { get; set; } = new();

    /// <summary>Shortcuts also work while PadCast is in the background (handy with a Stream Deck).</summary>
    public bool GlobalHotkeys { get; set; }

    public string ScreenshotFolder { get; set; } = "";

    /// <summary>Show an icon in the notification area (tray) with a quick menu.</summary>
    public bool TrayIcon { get; set; } = true;

    /// <summary>Closing the window keeps PadCast running in the tray, so the iPad can still connect.</summary>
    public bool CloseToTray { get; set; }

    /// <summary>Show the UxPlay log under the video. Hidden unless the user opens it.</summary>
    public bool ShowLog { get; set; }

    /// <summary>Set once PadCast has given this PC its own receiver name (instead of plain "PadCast").</summary>
    public bool UniqueNameChecked { get; set; }

    /// <summary>The automatic name from the Windows account (0.5.1 to 1.0) was swapped for one from the PC.</summary>
    public bool NeutralNameChecked { get; set; }

    /// <summary>The quick start guide was finished or skipped (it opens by itself only on a new install).</summary>
    public bool QuickStartDone { get; set; }

    /// <summary>Mirroring sessions of a few minutes or more, for <see cref="SupportPrompt"/>. Nothing else uses it.</summary>
    public int MirrorSessions { get; set; }

    /// <summary>The "Enjoying PadCast?" card was shown; it never shows again.</summary>
    public bool SupportPromptShown { get; set; }

    /// <summary>Last version whose "What's new" the user has seen.</summary>
    public string LastSeenVersion { get; set; } = "";

    /// <summary>"New" dots the user already clicked away.</summary>
    public List<string> SeenBadges { get; set; } = new();

    public double PopOutLeft { get; set; } = double.NaN;
    public double PopOutTop { get; set; } = double.NaN;
    public double PopOutWidth { get; set; } = 480;
    public double PopOutHeight { get; set; } = 380;
    public bool PopOutTopmost { get; set; }
    public bool PopOutLockAspect { get; set; } = true;

    /// <summary>Embed the UxPlay video window inside the PadCast window.</summary>
    public bool EmbedVideo { get; set; } = true;

    /// <summary>Resize the window to the picture's shape (iPhone upright, iPad turned) instead of black bars.</summary>
    public bool FitWindowToVideo { get; set; } = true;

    /// <summary>Don't let the PC turn its screen off or go to sleep while a device is mirroring.</summary>
    public bool KeepAwake { get; set; } = true;

    /// <summary>Where the main window was when PadCast closed.</summary>
    public double WindowLeft { get; set; } = double.NaN;
    public double WindowTop { get; set; } = double.NaN;
    public double WindowWidth { get; set; } = double.NaN;
    public double WindowHeight { get; set; } = double.NaN;
    public bool WindowMaximized { get; set; }

    /// <summary>uxplay.exe path PadCast last offered (or added) a firewall rule for, so it asks only once.</summary>
    public string FirewallPromptedFor { get; set; } = "";

    /// <summary>Extra raw arguments appended at the end, for advanced users.</summary>
    public string ExtraArguments { get; set; } = "";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new JsonStringEnumConverter() },
    };

    public static ReceiverSettings Load(string path)
    {
        // A damaged file (power cut, full disk) falls back to the previous save, then to the defaults.
        foreach (var file in new[] { path, path + BackupSuffix })
        {
            try
            {
                if (File.Exists(file) &&
                    JsonSerializer.Deserialize<ReceiverSettings>(File.ReadAllText(file), JsonOptions) is { } s) return s;
            }
            catch (JsonException) { /* try the next one */ }
        }
        return new ReceiverSettings();
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Write a new file and swap it in, so the settings are never half written.
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, JsonOptions));
        if (IsReadable(path)) File.Copy(path, path + BackupSuffix, overwrite: true);
        File.Move(temp, path, overwrite: true);
    }

    private const string BackupSuffix = ".bak";

    /// <summary>False for a missing or damaged file, which must not replace a good backup.</summary>
    private static bool IsReadable(string path)
    {
        try { return File.Exists(path) && JsonSerializer.Deserialize<ReceiverSettings>(File.ReadAllText(path), JsonOptions) != null; }
        catch (JsonException) { return false; }
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public ReceiverSettings Clone() =>
        JsonSerializer.Deserialize<ReceiverSettings>(JsonSerializer.Serialize(this, JsonOptions), JsonOptions)!;
}
