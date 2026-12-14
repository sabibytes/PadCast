using System.Runtime.InteropServices;

namespace PadCast.Services;

/// <summary>Plays the user's own Windows "device connected / disconnected" sounds.</summary>
public static class Sounds
{
    private const uint SND_ASYNC = 0x0001;
    private const uint SND_NODEFAULT = 0x0002;
    private const uint SND_ALIAS = 0x00010000;

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern bool PlaySound(string sound, IntPtr module, uint flags);

    public static void Connected() => Play("DeviceConnect");
    public static void Disconnected() => Play("DeviceDisconnect");

    private static void Play(string alias)
    {
        try { PlaySound(alias, IntPtr.Zero, SND_ALIAS | SND_ASYNC | SND_NODEFAULT); }
        catch (Exception) { /* no sound is fine */ }
    }
}
