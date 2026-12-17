using System.Text.RegularExpressions;

namespace PadCast.Core;

public enum ReceiverState
{
    Stopped,
    Starting,
    /// <summary>Visible on the network, no iPad connected.</summary>
    Waiting,
    /// <summary>An iPad has connected, no video yet.</summary>
    Connected,
    /// <summary>Video is streaming.</summary>
    Mirroring,
}

/// <summary>
/// Follows UxPlay's console output and works out the receiver state.
/// UxPlay has no machine-readable status, so this matches its log lines (checked against UxPlay 1.74).
/// </summary>
public sealed partial class ReceiverStatus
{
    private readonly HashSet<int> _openSockets = new();

    public ReceiverState State { get; private set; } = ReceiverState.Stopped;
    public string? ClientName { get; private set; }
    public string? ClientModel { get; private set; }

    /// <summary>Size of the picture the device sends, once mirroring has started.</summary>
    public int VideoWidth { get; private set; }
    public int VideoHeight { get; private set; }
    public event Action? VideoSizeChanged;

    /// <summary>Another receiver on the network uses the same name (reported by PadCast's UxPlay).</summary>
    public event Action<string>? NameClash;

    /// <summary>The running UxPlay is PadCast's patched build: device lists and orientation change live.</summary>
    public bool LiveControls { get; private set; }

    /// <summary>UxPlay takes PadCast's volume and mute from the control file (no Windows mixer needed).</summary>
    public bool LiveVolume { get; private set; }
    public string? Codec { get; private set; }

    /// <summary>
    /// The iPad sent a video with an app's AirPlay button (YouTube, needs "-hls"): the PC plays it from the
    /// internet. State is Mirroring then, but there's no codec, picture size or recording.
    /// </summary>
    public bool PlayingVideo { get; private set; }
    /// <summary>deviceID of the connected client (from its connection request).</summary>
    public string? ClientId { get; private set; }

    /// <summary>
    /// Predicts whether UxPlay lets a device in (see <see cref="DeviceAccess.Admits"/>), so a refused
    /// device never shows as "connecting". Null: every device counts as admitted.
    /// </summary>
    public Func<string?, bool>? Admits { get; set; }

    /// <summary>A device that isn't allowed yet tried to connect: (name, model, deviceID).</summary>
    public event Action<KnownDevice>? DeviceRefused;

    private KnownDevice? _lastRequest;

    /// <summary>Raised when State, ClientName or Codec change.</summary>
    public event Action? Changed;

    public void OnProcessStarted()
    {
        _openSockets.Clear();
        ClientName = ClientModel = ClientId = Codec = null;
        VideoWidth = VideoHeight = 0;
        PlayingVideo = false;
        LiveControls = false;
        LiveVolume = false;
        Set(ReceiverState.Starting);
    }

    public void OnProcessExited()
    {
        _openSockets.Clear();
        ClientName = ClientModel = ClientId = Codec = null;
        VideoWidth = VideoHeight = 0;
        PlayingVideo = false;
        LiveControls = false;
        LiveVolume = false;
        Set(ReceiverState.Stopped);
    }

    /// <summary>Feeds one line of UxPlay output. Returns true if the line is an error.</summary>
    public bool ProcessLine(string line)
    {
        if (line.Contains(LiveControl.Marker, StringComparison.Ordinal))
        {
            LiveControls = true;
            LiveVolume = line.Contains(LiveControl.VolumeMarker, StringComparison.Ordinal);
            return false;
        }

        var clash = NameClashRegex().Match(line);
        if (clash.Success)
        {
            NameClash?.Invoke(clash.Groups["name"].Value);
            return false;
        }

        // Always printed when video starts or its size changes (e.g. an iPhone turning).
        var g = GeometryRegex().Match(line);
        if (g.Success)
        {
            var w = int.Parse(g.Groups["w"].Value);
            var h = int.Parse(g.Groups["h"].Value);
            if (w > 0 && h > 0 && (w != VideoWidth || h != VideoHeight))
            {
                VideoWidth = w;
                VideoHeight = h;
                VideoSizeChanged?.Invoke();
            }
            StartMirroring(g.Groups["codec"].Value == "h265" ? "HEVC" : "H.264");
            return false;
        }
        if (line.Contains("Begin streaming to GStreamer video pipeline", StringComparison.Ordinal))
        {
            if (State == ReceiverState.Connected) StartMirroring(Codec ?? "H.264");
            return false;
        }

        // AirPlay video from an app (UxPlay -hls): "on_video_play: location = …" starts it, stop/EOS ends it.
        if (line.Contains("on_video_play: location", StringComparison.Ordinal))
        {
            PlayingVideo = true;
            Codec = null;
            VideoWidth = VideoHeight = 0;
            Set(ReceiverState.Mirroring, force: true);
            return false;
        }
        if (line.Contains("on_video_stop", StringComparison.Ordinal)
            || line.Contains("hls video has sent EOS", StringComparison.Ordinal))
        {
            if (!PlayingVideo) return false;
            PlayingVideo = false;
            if (State == ReceiverState.Mirroring) Set(ReceiverState.Connected, force: true);
            return false;
        }

        if (line.Contains("Initialized server socket", StringComparison.Ordinal))
        {
            if (State == ReceiverState.Starting) Set(ReceiverState.Waiting);
            return false;
        }

        var m = ClientRequestRegex().Match(line);
        if (m.Success)
        {
            var id = m.Groups["id"].Value.Trim();
            _lastRequest = new KnownDevice
            {
                Id = DeviceAccess.IsValidId(id) ? id : "",
                Name = m.Groups["name"].Value.Trim(),
                Model = m.Groups["model"].Value.Trim(),
            };
            if (Admits != null && !Admits(_lastRequest.Id.Length > 0 ? _lastRequest.Id : null)) return false;
            ClientName = _lastRequest.Name;
            ClientModel = _lastRequest.Model;
            ClientId = _lastRequest.Id;
            if (State != ReceiverState.Mirroring) Set(ReceiverState.Connected, force: true);
            return false;
        }

        // UxPlay's own word on refusals (the prediction above only avoids a "connecting" flicker).
        if (line.Contains("client connections have been restricted", StringComparison.Ordinal))
        {
            if (_lastRequest != null) DeviceRefused?.Invoke(_lastRequest);
            if (State == ReceiverState.Connected && ClientId == _lastRequest?.Id) BackToWaiting();
            return false;
        }
        if (line.Contains("attempt to connect by blocked client", StringComparison.Ordinal))
        {
            if (State == ReceiverState.Connected && ClientId == _lastRequest?.Id) BackToWaiting();
            return false;
        }

        m = AcceptedRegex().Match(line);
        if (m.Success)
        {
            _openSockets.Add(int.Parse(m.Groups["sock"].Value));
            return false;
        }

        m = ClosedRegex().Match(line);
        if (m.Success)
        {
            _openSockets.Remove(int.Parse(m.Groups["sock"].Value));
            if (_openSockets.Count == 0 && State is ReceiverState.Connected or ReceiverState.Mirroring)
                BackToWaiting();
            return false;
        }

        if (line.Contains("h265 sps", StringComparison.Ordinal) || line.Contains("h265 vps", StringComparison.Ordinal))
        {
            StartMirroring("HEVC");
            return false;
        }
        if (line.Contains("SPS+PPS header", StringComparison.Ordinal))
        {
            StartMirroring("H.264");
            return false;
        }

        if (line.Contains("lost connection with client", StringComparison.Ordinal))
        {
            BackToWaiting();
            return true;
        }

        return line.StartsWith("*** ERROR", StringComparison.Ordinal);
    }

    private void StartMirroring(string codec)
    {
        if (State == ReceiverState.Mirroring && Codec == codec && !PlayingVideo) return;
        PlayingVideo = false;
        Codec = codec;
        Set(ReceiverState.Mirroring, force: true);
    }

    private void BackToWaiting()
    {
        _openSockets.Clear();
        ClientName = ClientModel = ClientId = Codec = null;
        VideoWidth = VideoHeight = 0;
        PlayingVideo = false;
        Set(ReceiverState.Waiting, force: true);
    }

    private void Set(ReceiverState state, bool force = false)
    {
        if (State == state && !force) return;
        State = state;
        Changed?.Invoke();
    }

    public string Describe() => State switch
    {
        ReceiverState.Stopped => "Stopped",
        ReceiverState.Starting => "Starting…",
        ReceiverState.Waiting => "Waiting for iPad — open Control Center → Screen Mirroring",
        ReceiverState.Connected => $"Connected: {ClientName ?? "iPad"}",
        ReceiverState.Mirroring when PlayingVideo => $"Playing a video from {ClientName ?? "iPad"}",
        ReceiverState.Mirroring => $"Mirroring {ClientName ?? "iPad"} ({Codec})",
        _ => State.ToString(),
    };

    [GeneratedRegex(@"connection request from (?<name>.*) \((?<model>[^()]*)\) with deviceID = (?<id>\S*)")]
    private static partial Regex ClientRequestRegex();

    [GeneratedRegex(@"codec is (?<codec>h26[45]): geometry is .*\(w,h\)=\((?<w>\d+),(?<h>\d+)\)\s*$")]
    private static partial Regex GeometryRegex();

    [GeneratedRegex("^PadCast: another receiver on the network is also called \"(?<name>.*)\"$")]
    private static partial Regex NameClashRegex();

    [GeneratedRegex(@"Accepted IPv[46] client on socket (?<sock>\d+)")]
    private static partial Regex AcceptedRegex();

    [GeneratedRegex(@"(?:Connection closed|Removing connection) (?:on|for) socket (?<sock>\d+)")]
    private static partial Regex ClosedRegex();
}
