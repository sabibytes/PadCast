namespace PadCast.Services;

public static class FirewallHelper
{
    public const string RuleName = "PadCast (UxPlay AirPlay receiver)";

    /// <summary>
    /// Adds an inbound allow rule for uxplay.exe on Private and work (domain) networks. Shows a UAC prompt.
    /// Returns false if the user cancelled the prompt.
    /// </summary>
    public static bool AddRule(string uxplayPath)
    {
        if (AppPackage.IsPackaged) return true; // the Store package brings its own rule
        var p = uxplayPath.Replace("'", "''");
        var script =
            $"Remove-NetFirewallRule -DisplayName '{RuleName}' -ErrorAction SilentlyContinue; " +
            $"New-NetFirewallRule -DisplayName '{RuleName}' -Direction Inbound -Program '{p}' " +
            "-Action Allow -Profile Private,Domain -Protocol Any | Out-Null";

        // -EncodedCommand avoids every quoting problem with paths.
        return SystemChecks.RunElevated(script);
    }
}
