namespace PadCast.Core;

/// <summary>
/// Puts a downloaded PadCast in place of the running one's files. Everything happens inside the install
/// folder (same drive), so moving is a quick rename and the old files can always be moved back.
/// <code>
/// PadCast\                    the install folder
///   PadCast.exe, uxplay\, …   replaced
///   .update-0.6.0\PadCast\    the new version, unpacked from the zip
///   .old-0.5.1\               the old files, while swapping; deleted at the next start
/// </code>
/// Files the release doesn't contain (anything the user put there) are left alone.
/// </summary>
public static class UpdateInstall
{
    public const string StagingPrefix = ".update-";
    public const string BackupPrefix = ".old-";
    public const string ApplyArgument = "--apply-update";
    public const string ExeName = "PadCast.exe";

    public static string StagingDir(string installDir, Version version) =>
        Path.Combine(installDir, StagingPrefix + version.ToString(3));

    /// <summary>
    /// Replaces each top-level file and folder of <paramref name="newAppDir"/> in <paramref name="installDir"/>.
    /// The old ones go to <paramref name="backupDir"/>. If anything fails, every change is undone and the
    /// error is thrown, so the old version still works.
    /// </summary>
    public static void Swap(string newAppDir, string installDir, string backupDir)
    {
        if (!File.Exists(Path.Combine(newAppDir, ExeName)))
            throw new InvalidOperationException($"The download has no {ExeName}.");

        var names = Directory.EnumerateFileSystemEntries(newAppDir).Select(Path.GetFileName).OfType<string>()
            .Where(n => !n.StartsWith(StagingPrefix, StringComparison.Ordinal) && !n.StartsWith(BackupPrefix, StringComparison.Ordinal))
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();

        Directory.CreateDirectory(backupDir);
        var movedAway = new List<string>();
        var placed = new List<string>();
        try
        {
            foreach (var name in names)
            {
                var target = Path.Combine(installDir, name);
                if (!Exists(target)) continue;
                Move(target, Path.Combine(backupDir, name));
                movedAway.Add(name);
            }
            foreach (var name in names)
            {
                var source = Path.Combine(newAppDir, name);
                var target = Path.Combine(installDir, name);
                if (Directory.Exists(source)) Directory.Move(source, target);
                // Copied, not moved: in the normal flow the new PadCast.exe is the program doing this.
                else File.Copy(source, target);
                placed.Add(name);
            }
        }
        catch
        {
            Undo(installDir, backupDir, movedAway, placed, newAppDir);
            throw;
        }
    }

    private static void Undo(string installDir, string backupDir, List<string> movedAway, List<string> placed, string newAppDir)
    {
        foreach (var name in placed)
        {
            var target = Path.Combine(installDir, name);
            try
            {
                if (Directory.Exists(target)) Directory.Move(target, Path.Combine(newAppDir, name));
                else File.Delete(target);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        foreach (var name in movedAway)
        {
            try { Move(Path.Combine(backupDir, name), Path.Combine(installDir, name)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Deletes leftovers of earlier updates. Anything still in use stays until the next start.</summary>
    public static void CleanUp(string installDir, string? keep = null)
    {
        IEnumerable<string> dirs;
        try { dirs = Directory.EnumerateDirectories(installDir).ToList(); }
        catch (IOException) { return; }
        catch (UnauthorizedAccessException) { return; }
        foreach (var dir in dirs)
        {
            var name = Path.GetFileName(dir);
            if (!name.StartsWith(StagingPrefix, StringComparison.Ordinal) && !name.StartsWith(BackupPrefix, StringComparison.Ordinal)) continue;
            if (keep != null && string.Equals(Path.GetFullPath(dir), Path.GetFullPath(keep), StringComparison.OrdinalIgnoreCase)) continue;
            // Old files are only thrown away while the app itself is complete; otherwise they may be the only copy.
            if (name.StartsWith(BackupPrefix, StringComparison.Ordinal) && !IsComplete(installDir)) continue;
            try { Directory.Delete(dir, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// Arguments for the new PadCast.exe: which folder to update and which process to wait for.
    /// </summary>
    public static string[] ApplyArguments(string installDir, int waitForProcessId) =>
        new[] { ApplyArgument, installDir, waitForProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture) };

    /// <summary>Reads <see cref="ApplyArguments"/> back. Null if the arguments aren't an update request.</summary>
    public static (string InstallDir, int ProcessId)? ParseApplyArguments(IReadOnlyList<string> args)
    {
        for (var i = 0; i + 2 < args.Count; i++)
        {
            if (args[i] != ApplyArgument) continue;
            if (!Path.IsPathFullyQualified(args[i + 1])) return null;
            if (!int.TryParse(args[i + 2], System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out var pid)) return null;
            return (args[i + 1], pid);
        }
        return null;
    }

    /// <summary>The app's own files are all there.</summary>
    public static bool IsComplete(string dir) =>
        File.Exists(Path.Combine(dir, ExeName)) && File.Exists(UxPlayExe(dir));

    /// <summary>Where the release zip puts uxplay.exe (the same place <see cref="UxPlayLocator"/> looks first).</summary>
    public static string UxPlayExe(string appDir) =>
        Path.Combine(appDir, UxPlayEnvironment.BundleFolder, "bin", "uxplay.exe");

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    private static void Move(string from, string to)
    {
        if (Directory.Exists(from)) Directory.Move(from, to);
        else File.Move(from, to);
    }
}
