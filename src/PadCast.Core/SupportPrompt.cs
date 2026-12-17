namespace PadCast.Core;

/// <summary>
/// The one-time "Enjoying PadCast?" card. It waits until PadCast has really been useful (a number of
/// real mirroring sessions), shows between sessions, never during one, and never again after that.
/// </summary>
public static class SupportPrompt
{
    public const int SessionsBeforeAsking = 10;

    /// <summary>A quick test connection doesn't count; a real session does.</summary>
    public static readonly TimeSpan MinSession = TimeSpan.FromMinutes(2);

    /// <summary>Counts a mirroring session that just ended. True when the card should show now.</summary>
    public static bool SessionEnded(ReceiverSettings s, TimeSpan length)
    {
        if (length < MinSession) return false;
        if (s.MirrorSessions < int.MaxValue) s.MirrorSessions++;
        if (s.SupportPromptShown || s.MirrorSessions < SessionsBeforeAsking) return false;
        s.SupportPromptShown = true;
        return true;
    }
}
