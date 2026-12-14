using System.Diagnostics;
using System.IO;
using System.Text;
using PadCast.Interop;

namespace PadCast.Services;

/// <summary>Starts and stops uxplay.exe and forwards its output line by line.</summary>
public sealed class UxPlayRunner : IDisposable
{
    private Process? _process;
    private bool _stopRequested;

    /// <summary>Raised on a background thread for every output line.</summary>
    public event Action<string>? OutputLine;

    /// <summary>Raised on a background thread when the process ends. Argument: exit code, or null if we stopped it.</summary>
    public event Action<int?>? Exited;

    public bool IsRunning => _process is { HasExited: false };

    public int? ProcessId => IsRunning ? _process!.Id : null;

    public void Start(string exePath, IReadOnlyList<string> arguments)
    {
        if (IsRunning) throw new InvalidOperationException("UxPlay is already running.");

        var exeDir = Path.GetDirectoryName(exePath)!;
        var psi = new ProcessStartInfo(exePath)
        {
            WorkingDirectory = exeDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in arguments) psi.ArgumentList.Add(a);

        // Make sure the MSYS2 DLLs and GStreamer plugins next to uxplay.exe are found.
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        psi.Environment["PATH"] = exeDir + Path.PathSeparator + path;
        var pluginDir = Path.GetFullPath(Path.Combine(exeDir, "..", "lib", "gstreamer-1.0"));
        if (Directory.Exists(pluginDir) && !psi.Environment.ContainsKey("GST_PLUGIN_PATH"))
            psi.Environment["GST_PLUGIN_PATH"] = pluginDir;

        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) => { if (e.Data != null) OutputLine?.Invoke(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) OutputLine?.Invoke(e.Data); };
        process.Exited += (_, _) =>
        {
            int? code = null;
            try { code = _stopRequested ? null : process.ExitCode; } catch (InvalidOperationException) { }
            Exited?.Invoke(code);
        };

        _stopRequested = false;
        process.Start();
        try { Native.TieProcessLifetimeToApp(process.Handle); } catch { /* best effort */ }
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        _process = process;
    }

    public void Stop()
    {
        var p = _process;
        if (p == null) return;
        _stopRequested = true;
        try
        {
            if (!p.HasExited)
            {
                p.Kill(entireProcessTree: true);
                p.WaitForExit(3000);
            }
        }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
        p.Dispose();
        _process = null;
    }

    public void Dispose() => Stop();
}
