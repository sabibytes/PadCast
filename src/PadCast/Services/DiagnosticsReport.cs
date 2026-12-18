using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using PadCast.Core;

namespace PadCast.Services;

/// <summary>The text "Copy diagnostics" puts on the clipboard: facts that help with a bug report, nothing personal.</summary>
public static class DiagnosticsReport
{
    public static async Task<string> BuildAsync(ReceiverSettings settings, Version version, string? uxplayPath,
        string state, LinkInfo? link, IReadOnlyList<string> log, string? clientName)
    {
        var firewall = await Task.Run(() => FirewallRuleExists());
        var adapters = await Task.Run(() => { try { return NetworkProbe.DescribeAdapters().ToList(); } catch { return new List<string>(); } });

        var b = new StringBuilder();
        b.AppendLine("PadCast diagnostics").AppendLine();
        b.AppendLine($"PadCast   {version.ToString(3)}" + (AppPackage.IsPackaged ? " (Microsoft Store)" : ""));
        b.AppendLine($"UxPlay    {UxPlayCommit(uxplayPath)}");
        b.AppendLine($"Windows   {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
        b.AppendLine($".NET      {RuntimeInformation.FrameworkDescription}");
        b.AppendLine($"Receiver  {state}");
        b.AppendLine($"Firewall  {firewall}");
        if (link != null)
        {
            var a = NetworkAdvice.Assess(link, settings.Quality, settings.CustomHeight);
            b.AppendLine($"Network   {a.Summary} ({a.Rating}" + (link.SpeedMbps > 0 ? $", {NetworkAdvice.FormatSpeed(link.SpeedMbps)}" : "") + ")");
        }
        foreach (var adapter in adapters) b.AppendLine($"Adapter   {adapter}");

        b.AppendLine().AppendLine("Settings").AppendLine(Diagnostics.SettingsJson(settings));
        b.AppendLine().AppendLine($"Log (last {Math.Min(log.Count, 200)} lines)");
        foreach (var line in log.Skip(Math.Max(0, log.Count - 200))) b.AppendLine(line);

        var secrets = Diagnostics.SecretsFrom(settings, Environment.MachineName, Environment.UserName, clientName);
        return Diagnostics.Redact(b.ToString(), secrets);
    }

    private static string UxPlayCommit(string? uxplayPath)
    {
        if (string.IsNullOrEmpty(uxplayPath)) return "not found";
        var dir = Path.GetDirectoryName(uxplayPath) ?? "";
        foreach (var file in new[] { Path.Combine(dir, "licenses", "uxplay-commit.txt"), Path.Combine(dir, "..", "licenses", "uxplay-commit.txt") })
        {
            try
            {
                if (File.Exists(file)) return File.ReadAllText(file).Trim() is { Length: >= 7 } c ? c[..Math.Min(12, c.Length)] + " (bundled)" : "bundled";
            }
            catch (IOException) { }
        }
        return "own build";
    }

    /// <summary>"present", "missing" or "unknown". netsh's exit code says whether the rule exists in any language.</summary>
    private static string FirewallRuleExists()
    {
        try
        {
            var psi = new ProcessStartInfo("netsh")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var arg in new[] { "advfirewall", "firewall", "show", "rule", $"name={FirewallHelper.RuleName}" })
                psi.ArgumentList.Add(arg);
            using var p = Process.Start(psi);
            if (p == null) return "unknown";
            p.StandardOutput.ReadToEnd();
            p.StandardError.ReadToEnd();
            if (!p.WaitForExit(5000)) return "unknown";
            return p.ExitCode == 0 ? "PadCast rule present" : "PadCast rule missing";
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return "unknown";
        }
    }
}
