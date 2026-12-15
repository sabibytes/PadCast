using System.Text;

namespace PadCast.Core;

/// <summary>
/// The two small files PadCast's patched UxPlay reads while it runs, so allowing a device or
/// rotating the picture needs no restart (and no reconnect from the iPad).
/// </summary>
public static class LiveControl
{
    /// <summary>Printed by the patched UxPlay at start. Without it, changes need a restart as before.</summary>
    public const string Marker = "PadCast patch: live access, live orientation";

    /// <summary>Added to <see cref="Marker"/> by builds that also take the volume from the control file.</summary>
    public const string VolumeMarker = "live volume";

    public const string AccessVariable = "PADCAST_ACCESS_FILE";
    public const string ControlVariable = "PADCAST_CONTROL_FILE";

    /// <summary>Lines "restrict 0|1", "allow &lt;id&gt;", "block &lt;id&gt;". Invalid IDs are left out.</summary>
    public static string AccessFile(ReceiverSettings s)
    {
        var b = new StringBuilder();
        b.Append("restrict ").Append(s.AskBeforeNewDevices ? '1' : '0').Append('\n');
        foreach (var d in s.AllowedDevices.Where(d => DeviceAccess.IsValidId(d.Id))) b.Append("allow ").Append(d.Id).Append('\n');
        foreach (var d in s.BlockedDevices.Where(d => DeviceAccess.IsValidId(d.Id))) b.Append("block ").Append(d.Id).Append('\n');
        return b.ToString();
    }

    /// <summary>Lines "orientation &lt;method&gt;", "volume &lt;0..1&gt;" and "mute 0|1".</summary>
    public static string ControlFile(ReceiverSettings s) =>
        $"orientation {Orientation(s.Rotation, s.Flip)}\n" +
        $"volume {(Math.Clamp(s.Volume, 0, 100) / 100.0).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}\n" +
        $"mute {(s.Muted ? '1' : '0')}\n";

    /// <summary>One GStreamer videoflip method for a turn plus a flip, the same table UxPlay uses for -r and -f.</summary>
    public static string Orientation(VideoRotation rotation, VideoFlip flip) => (flip, rotation) switch
    {
        (VideoFlip.None, VideoRotation.None) => "identity",
        (VideoFlip.None, VideoRotation.Left) => "90l",
        (VideoFlip.None, VideoRotation.Right) => "90r",
        (VideoFlip.Both, VideoRotation.None) => "180",
        (VideoFlip.Both, VideoRotation.Left) => "90r",
        (VideoFlip.Both, VideoRotation.Right) => "90l",
        (VideoFlip.Horizontal, VideoRotation.None) => "horiz",
        (VideoFlip.Horizontal, VideoRotation.Left) => "ul-lr",
        (VideoFlip.Horizontal, VideoRotation.Right) => "ur-ll",
        (VideoFlip.Vertical, VideoRotation.None) => "vert",
        (VideoFlip.Vertical, VideoRotation.Left) => "ur-ll",
        (VideoFlip.Vertical, VideoRotation.Right) => "ul-lr",
        _ => "identity",
    };

    /// <summary>True if the picture's sides swap (a quarter turn), so its aspect ratio flips.</summary>
    public static bool SwapsSides(VideoRotation rotation) => rotation != VideoRotation.None;

    /// <summary>
    /// The settings with everything that can change live set to one value, so comparing two of these
    /// tells whether a restart is still needed.
    /// </summary>
    public static ReceiverSettings WithoutLiveSettings(ReceiverSettings s)
    {
        var c = s.Clone();
        c.Rotation = VideoRotation.None;
        c.Flip = VideoFlip.None;
        c.AskBeforeNewDevices = true;
        c.AllowedDevices = new();
        c.BlockedDevices = new();
        return c;
    }
}
