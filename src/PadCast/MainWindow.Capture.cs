using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Ellipse = System.Windows.Shapes.Ellipse;
using System.Windows.Threading;
using Microsoft.Win32;
using PadCast.Controls;
using PadCast.Core;
using PadCast.Interop;
using PadCast.Services;

namespace PadCast;

public partial class MainWindow
{
    // ================= Screenshot =================

    private void Screenshot_Click(object sender, RoutedEventArgs e)
    {
        MarkBadgeSeen(ScreenshotBadge);
        TakeScreenshot();
    }

    private void TakeScreenshot()
    {
        var hwnd = ActiveHost.HasLiveChild ? ActiveHost.AdoptedWindow : IntPtr.Zero;
        if (hwnd == IntPtr.Zero && _runner.ProcessId is int pid && Native.FindProcessWindows(pid) is { Count: > 0 } w)
            hwnd = w[0];
        if (hwnd == IntPtr.Zero || _status.State != ReceiverState.Mirroring)
        {
            ShowToast("Nothing to capture until your iPad is mirroring", success: false);
            return;
        }
        if (_popOut == null && WindowState == WindowState.Minimized)
        {
            ShowToast("Restore the window to take a screenshot", success: false);
            return;
        }
        try
        {
            var image = ScreenCapture.CaptureWindow(hwnd);
            if (image == null)
            {
                ShowToast("Screenshot failed", success: false);
                return;
            }
            var folder = _settings.ScreenshotFolder.Trim().Length > 0
                ? _settings.ScreenshotFolder
                : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "PadCast");
            _lastScreenshot = ScreenCapture.SavePng(image, folder, DateTime.Now);
            try { Clipboard.SetImage(image); } catch (Exception) { /* clipboard busy: the file is saved anyway */ }
            Log("Screenshot saved: " + _lastScreenshot);
            ShowToast("Screenshot saved and copied. Click to show it.", success: true);
        }
        catch (Exception ex)
        {
            Log("! Screenshot failed: " + ex.Message);
            ShowToast("Screenshot failed", success: false);
        }
    }

    private void ShowToast(string text, bool success, string? path = null, bool notify = true)
    {
        ToastText.Text = text;
        ToastButton.Tag = success ? path ?? _lastScreenshot : null;
        ToastButton.Visibility = Visibility.Visible;
        ((TextBlock)((StackPanel)ToastButton.Content).Children[0]).Text = success ? "\uE73E" : "\uE7BA";
        ((TextBlock)((StackPanel)ToastButton.Content).Children[0]).Foreground =
            (Brush)FindResource(success ? "Good" : "Warn");
        _toastTimer.Stop();
        _toastTimer.Start();

        // Background shortcut, popped-out video or tray: the message above can't be seen, so use Windows' own.
        var inFront = IsVisible && WindowState != WindowState.Minimized &&
                      Application.Current.Windows.OfType<Window>().Any(w => w.IsActive && w != _popOut);
        if (notify && !inFront && !App.ScreenshotMode)
            _tray?.ShowMessage("PadCast", text, ToastButton.Tag is string file ? () => ShowInExplorer(file) : null);
    }

    private void HideToast()
    {
        _toastTimer.Stop();
        ToastButton.Visibility = Visibility.Collapsed;
    }

    private void Toast_Click(object sender, RoutedEventArgs e)
    {
        if (ToastButton.Tag is string path) ShowInExplorer(path);
        HideToast();
    }

    // ================= Recording =================

    private void UpdateRecordingUi()
    {
        if (_recording.CurrentFile is not { } file || _recording.StartedAt is not { } start)
        {
            if (RecordingPill.Visibility == Visibility.Visible)
            {
                RecordingDot.BeginAnimation(OpacityProperty, null);
                RecordingPill.Visibility = Visibility.Collapsed;
            }
            return;
        }
        if (RecordingPill.Visibility != Visibility.Visible)
        {
            RecordingPill.Visibility = Visibility.Visible;
            _diskWarned = false;
            RecordingDot.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0.25, TimeSpan.FromSeconds(0.9))
            {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase(),
            });
        }
        long size = 0;
        try { size = new FileInfo(file).Length; } catch (Exception) { /* not created yet */ }
        RecordingText.Text = $"{RecordingTracker.FormatDuration(DateTime.Now - start)}   {RecordingTracker.FormatSize(size)}";
        RecordingPill.ToolTip = $"Recording to {file}\nClick to show it. Stops when the iPad disconnects or the receiver stops.";
        CheckDiskSpace(file);
    }

    /// <summary>Warns once per file when the disk is nearly full (UxPlay just stops writing then).</summary>
    private void CheckDiskSpace(string file)
    {
        if (_diskWarned || DateTime.Now - _diskCheckedAt < TimeSpan.FromSeconds(20)) return;
        _diskCheckedAt = DateTime.Now;
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(file))!);
            if (drive.AvailableFreeSpace > 2L << 30) return;
            _diskWarned = true;
            var left = RecordingTracker.FormatSize(drive.AvailableFreeSpace);
            Log($"! Only {left} free on {drive.Name}. The recording stops when the disk is full.");
            ShowToast($"Only {left} left on {drive.Name.TrimEnd('\\')}. The recording stops when it's full.", success: false);
        }
        catch (Exception) { /* network drive or gone: nothing to check */ }
    }

    private async void OnRecordingSaved(string file, DateTime start)
    {
        long size = 0;
        try { size = new FileInfo(file).Length; } catch (Exception) { }
        var length = RecordingTracker.FormatDuration(DateTime.Now - start);
        var device = _recordingDevice;
        _recordingDevice = null;
        if (size < 16 * 1024)
        {
            Log($"Recording {Path.GetFileName(file)} is empty (the iPad sent no video).");
            return;
        }
        file = await GiveFriendlyName(file, start, device);
        Log($"Recording saved: {file} ({length}, {RecordingTracker.FormatSize(size)})");
        ShowToast($"Recording saved, {length}. Click to show it.", success: true, path: file);
        _recordingsWindow?.Refresh();
    }

    /// <summary>
    /// Renames UxPlay's "PadCast_2026-12-15_18-20-04.1.H265.AAC.mp4" to "2026-12-15 18-20 iPad Air.mp4".
    /// UxPlay may still be closing the file, so it tries a few times; on failure the file keeps its name.
    /// </summary>
    private async Task<string> GiveFriendlyName(string file, DateTime start, string? device)
    {
        if (!RecordingLibrary.IsRawName(file) || Path.GetDirectoryName(file) is not { } dir) return file;
        var name = RecordingLibrary.FriendlyName(start, device, Path.GetExtension(file).ToLowerInvariant());
        foreach (var wait in new[] { 300, 700, 1500, 3000, 6000 })
        {
            await Task.Delay(wait);
            try
            {
                var target = RecordingLibrary.FreePath(dir, name, File.Exists);
                File.Move(file, target);
                return target;
            }
            catch (FileNotFoundException) { return file; }
            catch (IOException) { /* still open: try again */ }
            catch (UnauthorizedAccessException) { /* still open: try again */ }
        }
        Log($"Couldn't rename {Path.GetFileName(file)}, it keeps its name.");
        return file;
    }

    private void RecordingPill_Click(object sender, RoutedEventArgs e)
    {
        if (_recording.CurrentFile is { } f) ShowInExplorer(f);
    }

    internal static void ShowInExplorer(string path)
    {
        if (File.Exists(path))
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        else if (Path.GetDirectoryName(path) is { } dir && Directory.Exists(dir))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
    }
}
