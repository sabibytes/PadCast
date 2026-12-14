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

    /// <summary>Raised when State, ClientName or Codec change.</summary>
    public event Action? Changed;

    public void OnProcessStarted()
    {
        _openSockets.Clear();
        ClientName = ClientModel = Codec = null;
        Set(ReceiverState.Starting);
    }

    public void OnProcessExited()
    {
        _openSockets.Clear();
        ClientName = ClientModel = Codec = null;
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
            ClientName = m.Groups["name"].Value.Trim();
            ClientModel = m.Groups["model"].Value.Trim();
            if (State != ReceiverState.Mirroring) Set(ReceiverState.Connected, force: true);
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
        ClientName = ClientModel = Codec = null;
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

    [GeneratedRegex(@"connection request from (?<name>.*) \((?<model>[^()]*)\) with deviceID")]
    private static partial Regex ClientRequestRegex();

    [GeneratedRegex(@"Accepted IPv[46] client on socket (?<sock>\d+)")]
    private static partial Regex AcceptedRegex();

    [GeneratedRegex(@"(?:Connection closed|Removing connection) (?:on|for) socket (?<sock>\d+)")]
    private static partial Regex ClosedRegex();
}
