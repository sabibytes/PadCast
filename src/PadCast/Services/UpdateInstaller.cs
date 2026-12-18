using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using PadCast.Core;

namespace PadCast.Services;

public enum UpdateStep { Downloading, Checking, Unpacking, Restarting }

public readonly record struct UpdateProgress(UpdateStep Step, long Done = 0, long Total = 0);

/// <summary>A problem the user can read: what went wrong, in plain words.</summary>
public sealed class UpdateException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Downloads a release, checks it against its published SHA-256, unpacks it next to the app and hands over
/// to the new PadCast.exe, which swaps the files once this one has closed (see <see cref="ApplyAsync"/>).
/// </summary>
public static class UpdateInstaller
{
    /// <summary>The folder PadCast.exe runs from.</summary>
    public static string InstallDir => Path.GetDirectoryName(Environment.ProcessPath ?? AppContext.BaseDirectory)!;

    /// <summary>
    /// Only the release build (one PadCast.exe) updates itself. A developer build (PadCast.dll next to it)
    /// or a copy without its uxplay folder would get a different layout, so those use the release page.
    /// </summary>
    public static bool CanUpdateInPlace(ReleaseInfo release) =>
        !AppPackage.IsPackaged && release.Package != null &&
        string.Equals(Path.GetFileName(Environment.ProcessPath), UpdateInstall.ExeName, StringComparison.OrdinalIgnoreCase) &&
        !File.Exists(Path.Combine(InstallDir, "PadCast.dll")) &&
        UpdateInstall.IsComplete(InstallDir);

    /// <summary>Downloads and unpacks the update. Returns the new PadCast.exe, ready for <see cref="Launch"/>.</summary>
    public static async Task<string> PrepareAsync(ReleaseInfo release, IProgress<UpdateProgress> progress, CancellationToken ct)
    {
        var package = release.Package ?? throw new UpdateException("This release has no download for Windows.");
        var installDir = InstallDir;
        var staging = UpdateInstall.StagingDir(installDir, release.Version);
        UpdateInstall.CleanUp(installDir);
        try
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
            Directory.CreateDirectory(staging);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            throw new UpdateException($"PadCast can't write to its folder ({installDir}). Download the update instead.", ex);
        }

        try
        {
            using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PadCast", App.Version.ToString(3)));

            progress.Report(new(UpdateStep.Downloading, 0, package.Size));
            string expected;
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                cts.CancelAfter(TimeSpan.FromSeconds(30));
                expected = AppUpdate.ParseChecksum(await http.GetStringAsync(package.ChecksumUrl, cts.Token), package.Name)
                    ?? throw new UpdateException("The release's checksum file is damaged.");
            }

            var zip = Path.Combine(staging, package.Name);
            var actual = await DownloadAsync(http, package, zip, progress, ct);

            progress.Report(new(UpdateStep.Checking));
            if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(actual), Convert.FromHexString(expected)))
                throw new UpdateException("The download doesn't match the release's checksum. Nothing was changed.");

            progress.Report(new(UpdateStep.Unpacking));
            var files = Path.Combine(staging, "files");
            await Task.Run(() => ZipFile.ExtractToDirectory(zip, files), ct);
            File.Delete(zip);

            var exe = Path.Combine(files, "PadCast", UpdateInstall.ExeName);
            if (!File.Exists(exe) || !UpdateInstall.IsComplete(Path.Combine(files, "PadCast")))
                throw new UpdateException("The download is incomplete. Nothing was changed.");
            var fileVersion = AppUpdate.ParseVersion(FileVersionInfo.GetVersionInfo(exe).ProductVersion);
            if (fileVersion != release.Version)
                throw new UpdateException($"The download is version {fileVersion?.ToString(3) ?? "?"}, not {release.Version.ToString(3)}. Nothing was changed.");
            return exe;
        }
        catch (Exception ex)
        {
            TryDelete(staging);
            if (ex is OperationCanceledException && ct.IsCancellationRequested) throw;
            if (ex is UpdateException) throw;
            if (ex is HttpRequestException or TaskCanceledException)
                throw new UpdateException("The download stopped. Check your internet connection and try again.", ex);
            if (ex is IOException { HResult: unchecked((int)0x80070070) })
                throw new UpdateException("There isn't enough free space on the drive for the update.", ex);
            throw new UpdateException("The update couldn't be prepared: " + ex.Message, ex);
        }
    }

    /// <summary>Streams the zip to disk while hashing it. Returns the SHA-256 in hex.</summary>
    private static async Task<string> DownloadAsync(HttpClient http, UpdatePackage package, string path,
        IProgress<UpdateProgress> progress, CancellationToken ct)
    {
        using var response = await http.GetAsync(package.Url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        // HttpClient only follows redirects to HTTPS, so the file can't be swapped on the way.
        var total = response.Content.Headers.ContentLength ?? package.Size;
        if (total != package.Size) throw new UpdateException("The download has an unexpected size. Nothing was changed.");

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var source = await response.Content.ReadAsStreamAsync(ct);
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
        var buffer = new byte[1 << 16];
        long done = 0;
        var lastReport = 0L;
        int read;
        while (true)
        {
            // Stall guard: a read that gets nothing for 30 seconds ends the download.
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stall.CancelAfter(TimeSpan.FromSeconds(30));
            read = await source.ReadAsync(buffer, stall.Token);
            if (read == 0) break;
            hash.AppendData(buffer, 0, read);
            await file.WriteAsync(buffer.AsMemory(0, read), ct);
            done += read;
            if (done > package.Size) throw new UpdateException("The download has an unexpected size. Nothing was changed.");
            if (done - lastReport >= 1 << 20)
            {
                lastReport = done;
                progress.Report(new(UpdateStep.Downloading, done, package.Size));
            }
        }
        if (done != package.Size) throw new UpdateException("The download stopped early. Try again.");
        progress.Report(new(UpdateStep.Downloading, done, package.Size));
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    /// <summary>Starts the new PadCast.exe. It waits for this process to end, then swaps the files.</summary>
    public static void Launch(string newExe)
    {
        var info = new ProcessStartInfo(newExe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(newExe)! };
        foreach (var a in UpdateInstall.ApplyArguments(InstallDir, Environment.ProcessId)) info.ArgumentList.Add(a);
        using var _ = Process.Start(info) ?? throw new UpdateException("The new version didn't start.");
    }

    /// <summary>
    /// Runs inside the NEW PadCast.exe (started with --apply-update). Waits for the old app to close,
    /// swaps the files and starts the updated app. On failure the old files are put back and the old app
    /// is started again, so the user is never left without a working PadCast.
    /// </summary>
    public static async Task<Exception?> ApplyAsync(string installDir, int oldProcessId)
    {
        await Task.Run(() =>
        {
            try
            {
                using var old = Process.GetProcessById(oldProcessId);
                old.WaitForExit(30_000);
            }
            catch (ArgumentException) { } // already gone
        });

        var newAppDir = Path.GetDirectoryName(Environment.ProcessPath!)!;
        Exception? last = null;
        // uxplay.exe or an antivirus scan can hold a file for a moment after the old app closed.
        for (var attempt = 0; attempt < 15; attempt++)
        {
            var backup = Path.Combine(installDir, UpdateInstall.BackupPrefix + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            try
            {
                await Task.Run(() => UpdateInstall.Swap(newAppDir, installDir, backup));
                last = null;
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                last = ex;
                DeleteIfEmpty(backup);
                await Task.Delay(1000);
            }
            catch (Exception ex)
            {
                last = ex;
                DeleteIfEmpty(backup);
                break;
            }
        }

        if (last == null && !AppPackage.IsPackaged) InstallerEntry.SetVersion(installDir, App.Version);

        var exe = Path.Combine(installDir, UpdateInstall.ExeName);
        try
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = installDir })?.Dispose();
        }
        catch (Exception ex) when (last == null)
        {
            last = ex;
        }
        catch (Exception) { }
        return last;
    }

    /// <summary>The swap moves everything back on failure. If that didn't fully work, the old files stay here.</summary>
    private static void DeleteIfEmpty(string dir)
    {
        try { if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void TryDelete(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
