using System.Text.RegularExpressions;

namespace PadCast.Core;

/// <summary>An iPad or iPhone the user allowed or blocked. <see cref="Id"/> is UxPlay's deviceID.</summary>
public sealed class KnownDevice
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Model { get; set; } = "";
}

/// <summary>Which devices may connect. Mirrors UxPlay's -restrict / -allow / -block (with PadCast's patch).</summary>
public static partial class DeviceAccess
{
    /// <summary>UxPlay sends deviceIDs like "AA:BB:CC:DD:EE:FF". Anything else is never stored or passed on.</summary>
    public static bool IsValidId(string? id) => id != null && IdRegex().IsMatch(id);

    public static bool IsAllowed(ReceiverSettings s, string? id) =>
        s.AllowedDevices.Any(d => d.Id == id);

    public static bool IsBlocked(ReceiverSettings s, string? id) =>
        s.BlockedDevices.Any(d => d.Id == id);

    /// <summary>Whether UxPlay will let this device in.</summary>
    public static bool Admits(ReceiverSettings s, string? id)
    {
        if (id == null) return !s.AskBeforeNewDevices;
        if (IsBlocked(s, id)) return false;
        return !s.AskBeforeNewDevices || IsAllowed(s, id);
    }

    public static void Allow(ReceiverSettings s, KnownDevice device)
    {
        if (!IsValidId(device.Id)) return;
        s.BlockedDevices.RemoveAll(d => d.Id == device.Id);
        s.AllowedDevices.RemoveAll(d => d.Id == device.Id);
        s.AllowedDevices.Add(device);
    }

    public static void Block(ReceiverSettings s, KnownDevice device)
    {
        if (!IsValidId(device.Id)) return;
        s.AllowedDevices.RemoveAll(d => d.Id == device.Id);
        s.BlockedDevices.RemoveAll(d => d.Id == device.Id);
        s.BlockedDevices.Add(device);
    }

    public static void Forget(ReceiverSettings s, string id)
    {
        s.AllowedDevices.RemoveAll(d => d.Id == id);
        s.BlockedDevices.RemoveAll(d => d.Id == id);
    }

    [GeneratedRegex("^[0-9A-Fa-f]{2}(:[0-9A-Fa-f]{2}){5}$")]
    private static partial Regex IdRegex();
}
