namespace PadCast.Core;

/// <summary>
/// When UxPlay quits by itself (it does on any video error), PadCast starts it again so the iPad can
/// reconnect. A receiver that keeps failing straight away is left stopped instead of restarting forever.
/// </summary>
public sealed class RestartPolicy
{
    private readonly Queue<DateTime> _restarts = new();

    public int MaxRestarts { get; init; } = 3;
    public TimeSpan Window { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Whether to restart now. Counts the restart when it says yes.</summary>
    public bool TryRestart(DateTime now)
    {
        while (_restarts.Count > 0 && now - _restarts.Peek() > Window) _restarts.Dequeue();
        if (_restarts.Count >= MaxRestarts) return false;
        _restarts.Enqueue(now);
        return true;
    }

    public void Reset() => _restarts.Clear();
}
