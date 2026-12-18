using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace PadCast.Services;

/// <summary>
/// The Microsoft Store version runs as an MSIX package. Windows then installs updates, the firewall rule
/// comes with the package, and "start with Windows" is a startup task the user switches in Windows Settings.
/// Everything else is the same app.
/// </summary>
public static class AppPackage
{
    /// <summary>Application Id in ci/store/AppxManifest.xml.</summary>
    public const string AppId = "PadCast";
    /// <summary>StartupTask TaskId in ci/store/AppxManifest.xml.</summary>
    public const string StartupTaskId = "PadCastStartup";

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFamilyName(ref uint length, StringBuilder? name);

    /// <summary>"12345Name.PadCast_abcd1234" in the Store version, null otherwise.</summary>
    public static string? FamilyName { get; } = ReadFamilyName();

    public static bool IsPackaged => FamilyName != null || Simulated;

    /// <summary>For CI screenshots of the Store version's settings (--demo store).</summary>
    internal static bool Simulated { get; set; }

    private static string? ReadFamilyName()
    {
        try
        {
            uint length = 0;
            if (GetCurrentPackageFamilyName(ref length, null) != 122 /* ERROR_INSUFFICIENT_BUFFER */) return null;
            var sb = new StringBuilder((int)length);
            return GetCurrentPackageFamilyName(ref length, sb) == 0 ? sb.ToString() : null;
        }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException) { return null; }
    }

    /// <summary>Starts PadCast again the way the Start menu does (a packaged exe can't simply be run).</summary>
    public static void Relaunch() =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{FamilyName}!{AppId}") { UseShellExecute = true });

    public static void OpenStoreUpdates() => Open("ms-windows-store://downloadsandupdates");

    public static void OpenStartupSettings() => Open("ms-settings:startupapps");

    private static void Open(string uri)
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
        catch (Exception) { /* Store or Settings missing: nothing else to try */ }
    }

    /// <summary>
    /// Whether the startup task is on, read from where Windows keeps its state
    /// (0 = off, 1 = off by the user, 2 = on, 4/5 = on or off by policy).
    /// </summary>
    public static bool StartupEnabled()
    {
        if (FamilyName == null) return false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                $@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData\{FamilyName}\{StartupTaskId}");
            return key?.GetValue("State") is int state && state is 2 or 4;
        }
        catch (Exception) { return false; }
    }
}
