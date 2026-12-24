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
    // ================= Settings window =================

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        MarkBadgeSeen(SettingsBadge);
        OpenSettings("General");
    }

    private void OpenSettings(string page)
    {
        ReadFromUi();
        var before = _settings;
        var dlg = new SettingsWindow(before, _version, page)
        {
            Owner = this,
            CheckForUpdatesNow = () => CheckForUpdatesAsync(manual: true),
            InstallUpdateNow = () => Dispatcher.BeginInvoke(StartUpdate),
            Log = Log,
            CopyDiagnostics = CopyDiagnosticsAsync,
        };
        dlg.ShowWhatsNew = () => ShowWhatsNew(dlg);
        dlg.ShowQuickStart = () => Dispatcher.BeginInvoke(() => ShowQuickStart(this), DispatcherPriority.Background);
        _hotkeys.Suspended = true;
        bool saved;
        try { saved = dlg.ShowDialog() == true; }
        finally { _hotkeys.Suspended = false; }
        if (!saved) return;

        var after = dlg.Result;
        // Keep anything that changed meanwhile outside the dialog (update check time, skipped version).
        after.LastUpdateCheckUtc = before.LastUpdateCheckUtc;
        after.SkippedVersion = before.SkippedVersion;
        after.MirrorSessions = _settings.MirrorSessions;
        after.SupportPromptShown = _settings.SupportPromptShown;
        after.Volume = _settings.Volume;
        after.Muted = _settings.Muted; // the tray menu can mute while this dialog is open
        _settings = after;

        if (after.StartWithWindows != Autostart.IsEnabled() && !Autostart.Set(after.StartWithWindows))
            Log("! Couldn't change \"Start with Windows\".");
        _hotkeys.Global = after.GlobalHotkeys;
        _hotkeys.Refresh();
        if (_hotkeys.Failed.Count > 0)
            Log("! These shortcuts are taken by another app and only work inside PadCast: " +
                string.Join(", ", _hotkeys.Failed));
        UpdateShortcutHints();
        _popOut?.UpdatePin();

        LoadToUi();
        UpdateTray();
        if (before.DeviceName != _settings.DeviceName) NameClashCard.Visibility = Visibility.Collapsed;
        Dispatcher.BeginInvoke(FitToVideo, DispatcherPriority.Loaded); // rotation may have turned the picture
        CheckRestartNeeded();
        TrySaveSettings();
        UpdateStatusUi();
    }

    /// <summary>Shows "Restart to use the new settings" when the running receiver was started differently.</summary>
    private void CheckRestartNeeded()
    {
        if (!_runner.IsRunning || _activeSettings is not { } a)
        {
            SetRestartHint(false);
            return;
        }
        var stamp = new DateTime(2000, 1, 1);
        // PadCast's UxPlay takes device lists and rotation live; only other changes need a restart.
        var (before, after) = _status.LiveControls
            ? (LiveControl.WithoutLiveSettings(a), LiveControl.WithoutLiveSettings(_settings))
            : (a, _settings);
        var then = UxPlayArguments.ToDisplayString(UxPlayArguments.Build(before, stamp, null, null));
        var now = UxPlayArguments.ToDisplayString(UxPlayArguments.Build(after, stamp, null, null));
        SetRestartHint(then != now || a.MusicMode != _settings.MusicMode || a.ShowStreamStats != _settings.ShowStreamStats ||
                       a.EmbedVideo != _settings.EmbedVideo || a.UxPlayPath != _settings.UxPlayPath);
    }

    // ================= Shortcut hints =================

    private string KeyName(HotkeyAction action, string fallback = "") =>
        _hotkeys.KeyFor(action)?.ToDisplayString() ?? fallback;

    private string Hint(HotkeyAction action) => KeyName(action) is { Length: > 0 } k ? $" ({k})" : "";

    private void UpdateShortcutHints()
    {
        StartStopKey.Text = KeyName(HotkeyAction.StartStop);
        CleanViewButton.ToolTip = "Only the video, borderless fullscreen – for OBS window capture" +
                                  Hint(HotkeyAction.CleanView) + ". Esc leaves it.";
        LogToggleButton.ToolTip = "Show or hide what the receiver is doing" + Hint(HotkeyAction.ToggleLog);
        MuteButton.ToolTip = "Mute / unmute" + Hint(HotkeyAction.Mute);
        ScreenshotButton.ToolTip = "Save a PNG of the video to Pictures\\PadCast and copy it" + Hint(HotkeyAction.Screenshot);
        DrawButton.ToolTip = "Draw on the picture with a pen or highlighter" + Hint(HotkeyAction.Draw);
        UpdatePopOutUi();
    }

    // ================= Settings <-> UI =================

    private void LoadToUi()
    {
        _loadingUi = true;
        var s = _settings;
        QualityCombo.SelectedIndex = (int)s.Quality;
        RecordCheck.IsChecked = s.RecordToMp4;
        VolumeSlider.Value = Math.Clamp(s.Volume, 0, 100);
        _loadingUi = false;
        UpdateVolumeUi();
        UpdateAudioCard();
        UpdateQualityUi();
        UpdateRecordHint();
    }

    /// <summary>Reads the quick settings in the sidebar. Everything else is changed in the Settings window.</summary>
    private void ReadFromUi()
    {
        var s = _settings;
        s.Quality = (QualityPreset)Math.Max(0, QualityCombo.SelectedIndex);
        s.RecordToMp4 = RecordCheck.IsChecked == true;
    }

    private static int ParseInt(string text, int fallback) =>
        int.TryParse(text.Trim(), out var v) ? v : fallback;

    private void TrySaveSettings()
    {
        try { _settings.Save(SettingsPath); }
        catch (Exception ex) { Log("! Could not save settings: " + ex.Message); }
        WriteLiveFiles();
    }
}
