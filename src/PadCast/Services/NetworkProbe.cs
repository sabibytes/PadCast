using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using PadCast.Core;

namespace PadCast.Services;

/// <summary>
/// Finds the adapter this PC uses for the local network and reads its speed, and for Wi-Fi the band
/// and signal from the native WLAN API (locale-independent, unlike parsing netsh).
/// </summary>
public static class NetworkProbe
{
    public static LinkInfo Probe()
    {
        var nic = PickAdapter();
        if (nic == null) return new LinkInfo(LinkKind.None);
        var mbps = nic.Speed > 0 ? nic.Speed / 1_000_000.0 : 0;
        return nic.NetworkInterfaceType switch
        {
            NetworkInterfaceType.Wireless80211 => Wlan.Read(nic.Id) is { } w
                ? new LinkInfo(LinkKind.WiFi, w.RxMbps > 0 ? w.RxMbps : mbps, w.BandGHz, w.Signal)
                : new LinkInfo(LinkKind.WiFi, mbps),
            NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT
                or NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.Ethernet3Megabit
                => new LinkInfo(LinkKind.Ethernet, mbps),
            _ => new LinkInfo(LinkKind.Other, mbps),
        };
    }

    /// <summary>Short adapter facts for diagnostics: type, speed, up/down. No addresses.</summary>
    public static IEnumerable<string> DescribeAdapters() =>
        Usable(NetworkInterface.GetAllNetworkInterfaces(), requireGateway: false)
            .Select(n => $"{n.NetworkInterfaceType}, {NetworkAdvice.FormatSpeed(n.Speed / 1_000_000.0)}" +
                         (HasGateway(n) ? ", default route" : "") +
                         (LooksVirtual(n) ? ", virtual" : ""));

    private static NetworkInterface? PickAdapter()
    {
        NetworkInterface[] all;
        try { all = NetworkInterface.GetAllNetworkInterfaces(); }
        catch (NetworkInformationException) { return null; }
        var candidates = Usable(all, requireGateway: true).Where(n => !LooksVirtual(n)).ToList();
        // Both cable and Wi-Fi up: AirPlay works over either, and the cable is what matters.
        return candidates.OrderBy(n => n.NetworkInterfaceType switch
        {
            NetworkInterfaceType.Wireless80211 => 1,
            NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT
                or NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.Ethernet3Megabit => 0,
            _ => 2,
        }).FirstOrDefault();
    }

    private static IEnumerable<NetworkInterface> Usable(IEnumerable<NetworkInterface> all, bool requireGateway) =>
        all.Where(n => n.OperationalStatus == OperationalStatus.Up &&
                       n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) &&
                       (!requireGateway || HasGateway(n)));

    private static bool HasGateway(NetworkInterface n)
    {
        try
        {
            return n.GetIPProperties().GatewayAddresses.Any(g =>
                g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(System.Net.IPAddress.Any));
        }
        catch (NetworkInformationException) { return false; }
    }

    private static bool LooksVirtual(NetworkInterface n)
    {
        var d = n.Description + " " + n.Name;
        return new[] { "Virtual", "Hyper-V", "vEthernet", "VPN", "TAP-", "WireGuard", "Tailscale", "ZeroTier", "VMware", "VirtualBox" }
            .Any(k => d.Contains(k, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Native Wi-Fi API (wlanapi.dll). Struct offsets are from wlanapi.h; read by offset to avoid big marshalling structs.</summary>
internal static class Wlan
{
    public sealed record Reading(int Signal, double RxMbps, double? BandGHz);

    private const int CurrentConnection = 7, ChannelNumber = 8, StateConnected = 1;

    [DllImport("wlanapi.dll")]
    private static extern int WlanOpenHandle(int clientVersion, IntPtr reserved, out int negotiated, out IntPtr handle);
    [DllImport("wlanapi.dll")]
    private static extern int WlanCloseHandle(IntPtr handle, IntPtr reserved);
    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(IntPtr memory);
    [DllImport("wlanapi.dll")]
    private static extern int WlanQueryInterface(IntPtr handle, ref Guid iface, int opCode, IntPtr reserved,
        out int size, out IntPtr data, IntPtr valueType);
    [DllImport("wlanapi.dll")]
    private static extern int WlanGetNetworkBssList(IntPtr handle, ref Guid iface, IntPtr ssid, int bssType,
        [MarshalAs(UnmanagedType.Bool)] bool securityEnabled, IntPtr reserved, out IntPtr list);

    /// <param name="adapterId">NetworkInterface.Id, which is the interface GUID in braces.</param>
    public static Reading? Read(string adapterId)
    {
        if (!Guid.TryParse(adapterId, out var guid)) return null;
        IntPtr handle = IntPtr.Zero, conn = IntPtr.Zero;
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out handle) != 0) return null;
            if (WlanQueryInterface(handle, ref guid, CurrentConnection, IntPtr.Zero, out var size, out conn, IntPtr.Zero) != 0
                || size < 588)
                return null;
            // WLAN_CONNECTION_ATTRIBUTES: isState @0, profile name @8, association attributes @520:
            // SSID @520, BSS type @556, BSSID @560, PHY type @568, PHY index @572, signal @576, rx kbps @580.
            if (Marshal.ReadInt32(conn, 0) != StateConnected) return null;
            var signal = Math.Clamp(Marshal.ReadInt32(conn, 576), 0, 100);
            var rx = (uint)Marshal.ReadInt32(conn, 580) / 1000.0;
            var bssid = new byte[6];
            Marshal.Copy(conn + 560, bssid, 0, 6);
            return new Reading(signal, rx, Band(handle, ref guid, bssid));
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return null; // No Wi-Fi service (e.g. Windows Server without the feature).
        }
        finally
        {
            if (conn != IntPtr.Zero) WlanFreeMemory(conn);
            if (handle != IntPtr.Zero) WlanCloseHandle(handle, IntPtr.Zero);
        }
    }

    private static double? Band(IntPtr handle, ref Guid guid, byte[] bssid)
    {
        // Exact: the connected access point's centre frequency from the scan list.
        IntPtr list = IntPtr.Zero;
        try
        {
            if (WlanGetNetworkBssList(handle, ref guid, IntPtr.Zero, 3 /* any */, false, IntPtr.Zero, out list) == 0)
            {
                // WLAN_BSS_LIST: total size @0, count @4, entries @8, 360 bytes each.
                // WLAN_BSS_ENTRY: BSSID @40, centre frequency in kHz @92.
                var count = Marshal.ReadInt32(list, 4);
                var entry = new byte[6];
                for (var i = 0; i < count && i < 512; i++)
                {
                    var p = list + 8 + i * 360;
                    Marshal.Copy(p + 40, entry, 0, 6);
                    if (!entry.AsSpan().SequenceEqual(bssid)) continue;
                    var khz = (uint)Marshal.ReadInt32(p, 92);
                    if (khz > 0) return khz / 1_000_000.0;
                }
            }
        }
        finally
        {
            if (list != IntPtr.Zero) WlanFreeMemory(list);
        }

        // Fallback: the channel number. 1–14 is 2.4 GHz, unless it is 6 GHz, which this can't tell apart.
        IntPtr data = IntPtr.Zero;
        try
        {
            if (WlanQueryInterface(handle, ref guid, ChannelNumber, IntPtr.Zero, out var size, out data, IntPtr.Zero) != 0
                || size < 4)
                return null;
            var channel = Marshal.ReadInt32(data);
            return channel switch { >= 1 and <= 14 => 2.4, > 14 => 5.0, _ => null };
        }
        finally
        {
            if (data != IntPtr.Zero) WlanFreeMemory(data);
        }
    }
}
