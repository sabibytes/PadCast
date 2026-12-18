using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace PadCast.Services;

public enum CheckResult { Ok, Problem, Unknown }

/// <summary>One network Windows is connected to, and whether it counts as Public, Private or a work domain.</summary>
public sealed record ConnectedNetwork(string Name, NetworkCategory Category);

public enum NetworkCategory { Public = 0, Private = 1, Domain = 2 }

/// <summary>
/// The two Windows settings that most often stop an iPad from finding the PC: the firewall rule for
/// uxplay.exe, and a network marked "Public" (Windows then hides the PC from other devices).
/// </summary>
public static class SystemChecks
{
    /// <summary>Whether PadCast's firewall rule exists and is for this uxplay.exe.</summary>
    public static CheckResult FirewallRule(string uxplayPath)
    {
        // The Store package brings its own rule (see ci/store/AppxManifest.xml).
        if (AppPackage.IsPackaged) return CheckResult.Ok;
        try
        {
            var psi = new ProcessStartInfo("netsh")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            foreach (var arg in new[] { "advfirewall", "firewall", "show", "rule", $"name={FirewallHelper.RuleName}", "verbose" })
                psi.ArgumentList.Add(arg);
            using var p = Process.Start(psi);
            if (p == null) return CheckResult.Unknown;
            var output = p.StandardOutput.ReadToEnd();
            p.StandardError.ReadToEnd();
            if (!p.WaitForExit(10_000)) return CheckResult.Unknown;
            // Not found: netsh exits with 1. Found: the program path is in the (translated) output.
            if (p.ExitCode != 0) return CheckResult.Problem;
            return output.Contains(uxplayPath, StringComparison.OrdinalIgnoreCase) ? CheckResult.Ok : CheckResult.Problem;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return CheckResult.Unknown;
        }
    }

    /// <summary>
    /// The networks Windows is connected to right now, from the Network List Manager (no admin needed).
    /// Null if Windows wouldn't say.
    /// </summary>
    public static IReadOnlyList<ConnectedNetwork>? ConnectedNetworks()
    {
        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"));
            if (type == null) return null;
            dynamic manager = Activator.CreateInstance(type)!;
            var list = new List<ConnectedNetwork>();
            // 1 = NLM_ENUM_NETWORK_CONNECTED
            foreach (dynamic network in manager.GetNetworks(1))
            {
                string name = network.GetName();
                int category = network.GetCategory();
                list.Add(new ConnectedNetwork(name, Enum.IsDefined(typeof(NetworkCategory), category)
                    ? (NetworkCategory)category : NetworkCategory.Public));
            }
            return list;
        }
        catch (Exception)
        {
            // COM missing or refused: the guide then says it couldn't check, instead of guessing.
            return null;
        }
    }

    /// <summary>
    /// Marks the networks Windows is connected to right now as Private. Shows a UAC prompt.
    /// False if the prompt was cancelled or it failed.
    /// </summary>
    public static bool MakeConnectedNetworksPrivate()
    {
        const string script =
            "Get-NetConnectionProfile | Where-Object NetworkCategory -eq 'Public' | " +
            "Set-NetConnectionProfile -NetworkCategory Private -ErrorAction Stop";
        return RunElevated(script);
    }

    internal static bool RunElevated(string script)
    {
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
            if (proc == null) return false;
            proc.WaitForExit();
            return proc.ExitCode == 0;
        }
        catch (Win32Exception)
        {
            return false; // UAC prompt cancelled
        }
    }
}
