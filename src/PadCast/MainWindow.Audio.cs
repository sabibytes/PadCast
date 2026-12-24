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
    // ================= Volume =================

    private void Volume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (VolumeText == null) return; // during InitializeComponent
        _settings.Volume = (int)Math.Round(VolumeSlider.Value);
        if (_settings.Volume > 0 && _settings.Muted && !_loadingUi) _settings.Muted = false;
        UpdateVolumeUi();
        ApplyVolume();
    }

    private void Volume_Wheel(object sender, MouseWheelEventArgs e)
    {
        VolumeSlider.Value = Math.Clamp(VolumeSlider.Value + (e.Delta > 0 ? 5 : -5), 0, 100);
        e.Handled = true;
    }

    private void Mute_Click(object sender, RoutedEventArgs e) => ToggleMute();

    private void NudgeVolume(int delta)
    {
        if (_settings.Muted && delta > 0) _settings.Muted = false;
        VolumeSlider.Value = Math.Clamp(VolumeSlider.Value + delta, 0, 100);
        UpdateVolumeUi();
        ApplyVolume();
    }

    private void ToggleMute()
    {
        _settings.Muted = !_settings.Muted;
        UpdateVolumeUi();
        ApplyVolume();
    }

    private void UpdateVolumeUi()
    {
        var silent = _settings.Muted || _settings.Volume == 0;
        MuteIcon.Text = silent ? "\uE74F" : "\uE767";
        VolumeText.Text = _settings.Muted ? "Muted" : $"{_settings.Volume}%";
        VolumeSlider.Opacity = _settings.Muted ? 0.45 : 1;
    }

    private void ApplyVolume()
    {
        if (_runner.ProcessId is not int pid) return;
        if (_status.LiveVolume)
        {
            // UxPlay applies it itself. Keep Windows' per-app volume for uxplay.exe at 100%, which Windows
            // may remember from an older PadCast, so the two don't stack.
            var control = LiveControl.ControlFile(_settings);
            if (control != _lastControl) WriteLiveFiles();
            _audio.Apply(pid, 1f, false);
        }
        else
        {
            _audio.Apply(pid, _settings.Volume / 100f, _settings.Muted);
        }
    }

    // ================= Live changes (no restart) =================

    private static readonly string LiveDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PadCast", "live");
    private static readonly string AccessFile = Path.Combine(LiveDir, "access.txt");
    private static readonly string ControlFile = Path.Combine(LiveDir, "control.txt");
    private string? _lastControl;

    /// <summary>
    /// Hands the device lists and the picture orientation to the running UxPlay. PadCast's build reads
    /// them within a moment; other builds ignore them and get the same values as arguments at start.
    /// </summary>
    private void WriteLiveFiles()
    {
        if (App.ScreenshotMode) return;
        try
        {
            Directory.CreateDirectory(LiveDir);
            WriteAtomically(AccessFile, LiveControl.AccessFile(_settings));
            _lastControl = LiveControl.ControlFile(_settings);
            WriteAtomically(ControlFile, _lastControl);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log("! Could not hand the new settings to the receiver: " + ex.Message);
        }
    }

    /// <summary>UxPlay polls these files, so it must never see half of one.</summary>
    private static void WriteAtomically(string path, string text)
    {
        if (File.Exists(path) && File.ReadAllText(path) == text) return;
        var temp = path + ".tmp";
        File.WriteAllText(temp, text);
        File.Move(temp, path, overwrite: true);
    }

    private void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        ReadFromUi();
        UpdateRecordHint();
        CheckRestartNeeded();
        TrySaveSettings();
    }

    private void Quality_Changed(object sender, SelectionChangedEventArgs e)
    {
        UpdateQualityUi();
        Setting_Changed(sender, e);
    }

    private void UpdateQualityUi()
    {
        if (QualityHint == null) return;
        var preset = (QualityPreset)Math.Max(0, QualityCombo.SelectedIndex);
        QualityHint.Text = preset == QualityPreset.Custom
            ? $"{_settings.CustomWidth} × {_settings.CustomHeight}, {_settings.CustomFps} fps. Change it in Settings > Video."
            : SettingsWindow.QualityDescription(preset);
        if (ConnectionRow != null) UpdateConnectionUi();
    }

    private void UpdateRecordHint()
    {
        if (RecordHint == null) return;
        RecordHint.Text = "Saved to " + _settings.RecordingFolder;
        RecordHint.ToolTip = _settings.RecordingFolder;
        RecordHint.Visibility = RecordCheck.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateAudioCard()
    {
        var on = _settings.AudioEnabled;
        VolumeCard.IsEnabled = on;
        VolumeCard.ToolTip = on ? null : "Audio is turned off in Settings > Audio";
    }

    private void SetRestartHint(bool show)
    {
        RestartHint.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OpenRecordings_Click(object sender, RoutedEventArgs e) => OpenRecordings();

    private void OpenRecordings()
    {
        if (_settings.RecordingFolder.Trim().Length == 0) return;
        if (_recordingsWindow is { } open)
        {
            if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
            open.Activate();
            return;
        }
        _recordingsWindow = new RecordingsWindow(_settings.RecordingFolder.Trim(),
            () => _recording.CurrentFile is { } f && _recording.StartedAt is { } s ? (f, s) : null) { Owner = this };
        _recordingsWindow.Closed += (_, _) => _recordingsWindow = null;
        _recordingsWindow.Show();
    }
}
