using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace PadCast.Services;

public static class FirewallHelper
{
    public const string RuleName = "PadCast (UxPlay AirPlay receiver)";

    /// <summary>
    /// Adds an inbound allow rule for uxplay.exe on Private networks. Shows a UAC prompt.
    /// Returns false if the user cancelled the prompt.
    /// </summary>
    public static bool AddRule(string uxplayPath)
    {
        var p = uxplayPath.Replace("'", "''");
        var script =
            $"Remove-NetFirewallRule -DisplayName '{RuleName}' -ErrorAction SilentlyContinue; " +
            $"New-NetFirewallRule -DisplayName '{RuleName}' -Direction Inbound -Program '{p}' " +
            "-Action Allow -Profile Private -Protocol Any | Out-Null";

        // -EncodedCommand avoids every quoting problem with paths.
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var psi = new ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -EncodedCommand {encoded}")
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        try
        {
            using var proc = Process.Start(psi);
            proc?.WaitForExit();
            return proc?.ExitCode == 0;
        }
        catch (Win32Exception)
        {
            return false; // UAC prompt cancelled
        }
    }
}
