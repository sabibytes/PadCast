using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using PadCast.Core;

namespace PadCast.Services;

/// <summary>
/// Keeps crash reports in %LocalAppData%\PadCast. A crash PadCast couldn't show a window for is kept
/// as "pending" and offered for reporting at the next start.
/// </summary>
public static class CrashLog
{
    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PadCast");
    private static readonly string LogFile = Path.Combine(Dir, "crash.log");
    private static readonly string PendingFile = Path.Combine(Dir, "crash-pending.txt");
    private const long MaxLogBytes = 256 * 1024;

    /// <summary>The report for one crash: versions, the error, recent log lines. Names and IDs are removed.</summary>
    public static string Build(Exception ex, ReceiverSettings? settings, IReadOnlyList<string>? log, string? clientName)
    {
        var b = new StringBuilder();
        b.AppendLine($"PadCast   {App.Version.ToString(3)}");
        b.AppendLine($"Windows   {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
        b.AppendLine($".NET      {RuntimeInformation.FrameworkDescription}");
        b.AppendLine($"Time      {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        b.AppendLine().AppendLine(CrashReport.Describe(ex));
        if (log is { Count: > 0 })
        {
            b.AppendLine().AppendLine($"Log (last {Math.Min(log.Count, 30)} lines)");
            foreach (var line in log.Skip(Math.Max(0, log.Count - 30))) b.AppendLine(line);
        }
        var secrets = settings != null
            ? Diagnostics.SecretsFrom(settings, Environment.MachineName, Environment.UserName, clientName)
            : new[] { Environment.MachineName, Environment.UserName };
        return Diagnostics.Redact(b.ToString().TrimEnd(), secrets);
    }

    /// <summary>Adds the report to crash.log; with <paramref name="pending"/>, also keeps it for the next start. Never throws.</summary>
    public static void Write(string report, bool pending)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            if (File.Exists(LogFile) && new FileInfo(LogFile).Length > MaxLogBytes) File.Delete(LogFile);
            File.AppendAllText(LogFile, report + "\n\n----------------------------------------\n\n");
            if (pending) File.WriteAllText(PendingFile, report);
        }
        catch (Exception)
        {
            // Nowhere left to report a failure to write the crash report.
        }
    }

    /// <summary>The report of a crash at the last run, once; null if there was none.</summary>
    public static string? TakePending()
    {
        try
        {
            if (!File.Exists(PendingFile)) return null;
            var text = File.ReadAllText(PendingFile);
            File.Delete(PendingFile);
            return text.Length > 0 ? text : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
