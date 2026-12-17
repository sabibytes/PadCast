namespace PadCast.Core;

/// <summary>
/// Environment variables uxplay.exe needs, depending on where it comes from:
/// the copy bundled with a PadCast release, or a user's own MSYS2 install.
/// </summary>
public static class UxPlayEnvironment
{
    /// <summary>Folder (next to PadCast.exe) that release builds ship UxPlay in.</summary>
    public const string BundleFolder = "uxplay";

    /// <summary>True if <paramref name="exePath"/> is the UxPlay that ships with PadCast.</summary>
    public static bool IsBundled(string exePath, string appDirectory)
    {
        var bundleRoot = Path.GetFullPath(Path.Combine(appDirectory, BundleFolder)) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(exePath).StartsWith(bundleRoot, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Variables to set for the uxplay process. A null value means "remove this variable".
    /// </summary>
    /// <param name="exePath">uxplay.exe being started.</param>
    /// <param name="appDirectory">Folder of PadCast.exe.</param>
    /// <param name="cacheDirectory">Writable per-user folder, e.g. %LOCALAPPDATA%\PadCast.</param>
    /// <param name="currentPath">The current PATH value.</param>
    /// <param name="directoryExists">Injected for tests.</param>
    public static Dictionary<string, string?> For(string exePath, string appDirectory, string cacheDirectory,
        string currentPath, Func<string, bool>? directoryExists = null)
    {
        directoryExists ??= Directory.Exists;
        var exeDir = Path.GetDirectoryName(Path.GetFullPath(exePath))!;
        var prefix = Path.GetFullPath(Path.Combine(exeDir, ".."));
        var pluginDir = Path.Combine(prefix, "lib", "gstreamer-1.0");
        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        if (IsBundled(exePath, appDirectory))
        {
            // Self-contained: only use our own DLLs and plugins, never another GStreamer on the PC.
            var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            env["PATH"] = string.Join(Path.PathSeparator,
                new[] { exeDir, system, windows }.Where(p => !string.IsNullOrEmpty(p)));
            env["GST_PLUGIN_SYSTEM_PATH_1_0"] = pluginDir;
            env["GST_PLUGIN_SYSTEM_PATH"] = pluginDir;
            env["GST_PLUGIN_PATH_1_0"] = null;
            env["GST_PLUGIN_PATH"] = null;
            env["GST_PLUGIN_SCANNER_1_0"] = Path.Combine(prefix, "libexec", "gstreamer-1.0", "gst-plugin-scanner.exe");
            env["GST_PLUGIN_SCANNER"] = env["GST_PLUGIN_SCANNER_1_0"];
            // Own plugin cache, so it never clashes with another GStreamer install.
            env["GST_REGISTRY_1_0"] = Path.Combine(cacheDirectory, "gstreamer-registry.bin");
            env["GST_REGISTRY"] = env["GST_REGISTRY_1_0"];
            // HTTPS for videos from apps (souphttpsrc): only our TLS module, never one from another GLib install.
            env["GIO_MODULE_DIR"] = Path.Combine(prefix, "lib", "gio", "modules");
            env["GIO_EXTRA_MODULES"] = null;
        }
        else
        {
            // User's MSYS2 install: add its bin folder so its DLLs are found when started from outside MSYS2.
            env["PATH"] = exeDir + Path.PathSeparator + currentPath;
            if (directoryExists(pluginDir)) env["GST_PLUGIN_PATH"] = pluginDir;
        }
        return env;
    }
}
