using System.Runtime.InteropServices;

namespace PadCast.Services;

/// <summary>
/// One PadCast per signed-in user. Two would fight over the same AirPlay ports and settings, so starting it
/// again brings the open window to the front instead (easily missed when it lives in the tray).
/// </summary>
public static class SingleInstance
{
    private const string MutexName = @"Local\PadCast.Running";
    private const string ShowName = @"Local\PadCast.Show";

    private static Mutex? _running;
    private static EventWaitHandle? _show;
    private static RegisteredWaitHandle? _wait;

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    /// <summary>
    /// True if this is the only PadCast. Otherwise false, after asking the other one to show itself
    /// (unless <paramref name="quiet"/>, for a start by Windows at sign-in).
    /// </summary>
    public static bool Claim(bool quiet)
    {
        try
        {
            _show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowName);
            _running = new Mutex(false, MutexName, out var first);
            if (first) return true;
            if (!quiet)
            {
                AllowSetForegroundWindow(-1); // any process: only the one just started may hand this on
                _show.Set();
            }
            Release();
            return false;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.IO.IOException or WaitHandleCannotBeOpenedException)
        {
            return true; // e.g. the other one runs as administrator: better two than none
        }
    }

    /// <summary>Calls <paramref name="show"/> (on a background thread) whenever PadCast is started again.</summary>
    public static void Listen(Action show)
    {
        if (_show == null) return;
        _wait = ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => show(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    /// <summary>Lets the next PadCast start: called as soon as this one begins to close.</summary>
    public static void Release()
    {
        _wait?.Unregister(null);
        _wait = null;
        _running?.Dispose();
        _running = null;
        _show?.Dispose();
        _show = null;
    }
}
