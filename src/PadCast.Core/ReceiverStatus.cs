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
    public string? Codec { get; private set; }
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
        Set(ReceiverState.Starting);
    }

    public void OnProcessExited()
    {
        _openSockets.Clear();
        ClientName = ClientModel = ClientId = Codec = null;
        Set(ReceiverState.Stopped);
    }

    /// <summary>Feeds one line of UxPlay output. Returns true if the line is an error.</summary>
    public bool ProcessLine(string line)
    {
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
        if (State == ReceiverState.Mirroring && Codec == codec) return;
        Codec = codec;
        Set(ReceiverState.Mirroring, force: true);
    }

    private void BackToWaiting()
    {
        _openSockets.Clear();
        ClientName = ClientModel = ClientId = Codec = null;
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
        ReceiverState.Mirroring => $"Mirroring {ClientName ?? "iPad"} ({Codec})",
        _ => State.ToString(),
    };

    [GeneratedRegex(@"connection request from (?<name>.*) \((?<model>[^()]*)\) with deviceID = (?<id>\S*)")]
    private static partial Regex ClientRequestRegex();

    [GeneratedRegex(@"Accepted IPv[46] client on socket (?<sock>\d+)")]
    private static partial Regex AcceptedRegex();

    [GeneratedRegex(@"(?:Connection closed|Removing connection) (?:on|for) socket (?<sock>\d+)")]
    private static partial Regex ClosedRegex();
}
