using System.IO;
using Microsoft.Win32;

namespace PadCast.Services;

/// <summary>
/// The "Installed apps" entry the installer writes. PadCast updates itself without the installer,
/// so it keeps the version shown there (which winget also reads) in step.
/// </summary>
public static class InstallerEntry
{
    /// <summary>Must match AppId in ci/installer/PadCast.iss (Inno Setup adds "_is1").</summary>
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{6F3B2A1E-8C4D-4E5F-9A7B-2D1C0E9F8A61}_is1";

    /// <summary>Sets the shown version if the installer put PadCast into <paramref name="installDir"/>. Never throws.</summary>
    public static void SetVersion(string installDir, Version version)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key, writable: true);
            if (key?.GetValue("InstallLocation") is not string location || !SameFolder(location, installDir))
                return; // not installed, or this is an unzipped copy somewhere else
            key.SetValue("DisplayVersion", version.ToString(3));
        }
        catch (Exception)
        {
            // Only what Windows shows: uninstalling still removes the right folder.
        }
    }

    private static bool SameFolder(string a, string b) => string.Equals(
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);
}
