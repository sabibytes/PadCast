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
    // ================= Receiver name =================

    private void ShowNameClash(string name)
    {
        Log($"! Another receiver on your network is also called \"{name}\". iPads can't tell them apart.");
        NameClashTitle.Text = $"Another PC is also called \"{name}\"";
        NameClashCard.Visibility = Visibility.Visible;
        if (!IsActive || !IsVisible)
            _tray?.ShowMessage("Two receivers with the same name",
                $"Another PC is also called \"{name}\", so iPads may pick the wrong one. Click to rename this one.",
                () => { ShowFromTray(); OpenSettings("Connection"); });
    }

    private void NameClashRename_Click(object sender, RoutedEventArgs e) => OpenSettings("Connection");

    private void NameClashClose_Click(object sender, RoutedEventArgs e) => NameClashCard.Visibility = Visibility.Collapsed;

    // ================= Network check =================

    private LinkInfo? _link;
    private DateTime _linkCheckedAt;
    private bool _probing;

    /// <summary>Reads the PC's link in the background, at most every 15 s or when the network changes.</summary>
    private void ProbeNetwork(bool force = false)
    {
        if (App.ScreenshotMode || _probing) return;
        if (!force && DateTime.Now - _linkCheckedAt < TimeSpan.FromSeconds(15)) return;
        _probing = true;
        _linkCheckedAt = DateTime.Now;
        Task.Run(NetworkProbe.Probe).ContinueWith(t =>
        {
            _probing = false;
            if (t.IsCompletedSuccessfully) _link = t.Result;
            UpdateConnectionUi();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void UpdateConnectionUi()
    {
        if (_link == null)
        {
            ConnectionRow.Visibility = Visibility.Collapsed;
            return;
        }
        var preset = (QualityPreset)Math.Max(0, QualityCombo.SelectedIndex);
        var a = NetworkAdvice.Assess(_link, preset, _settings.CustomHeight);
        ConnectionRow.Visibility = Visibility.Visible;
        ConnectionText.Inlines.Clear();
        ConnectionText.Inlines.Add(new System.Windows.Documents.Run("This PC  ") { Foreground = (Brush)FindResource("Muted") });
        ConnectionText.Inlines.Add(new System.Windows.Documents.Run(a.Summary));
        ConnectionAdvice.Text = a.Advice ?? "";
        ConnectionAdvice.Visibility = a.Advice == null ? Visibility.Collapsed : Visibility.Visible;
        ConnectionDot.Fill = (Brush)FindResource(a.Rating switch
        {
            LinkRating.Good => "Good",
            LinkRating.Fair => "Warn",
            _ => "Danger",
        });
        var rating = a.Rating switch
        {
            LinkRating.Good => "Good for this quality",
            LinkRating.Fair => "Okay for this quality",
            _ => "Likely to stutter at this quality",
        };
        ConnectionRow.ToolTip = $"{rating}.\nThis checks the PC's side only. The iPad's Wi-Fi matters just as much.";
        AutomationProperties.SetHelpText(ConnectionRow, $"{a.Summary}. {rating}. {a.Advice}");
    }

    // ================= Live stats =================

    private void UpdateStatsText()
    {
        var s = _activeSettings;
        if (s == null || !s.ShowStreamStats || _status.State != ReceiverState.Mirroring)
        {
            StatsText.Text = "";
            StatsText.ToolTip = null;
            return;
        }
        var parts = new List<string> { _status.Codec ?? "Video" };
        if (_stats.Fps is double fps) parts.Add($"{fps:0} fps");
        if (_mirroringSince is DateTime since)
        {
            var t = DateTime.Now - since;
            parts.Add(t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"mm\:ss"));
        }
        StatsText.Text = string.Join("    ", parts);
        StatsText.ToolTip = _stats.Values.Count > 0
            ? "Reported by the iPad:\n" + _stats.Describe()
            : "Waiting for the iPad's first report…";
    }

    // ================= Status UI =================

    /// <summary>"Max's iPad", or the model name when the device didn't send a name.</summary>
    private string ClientLabel => DeviceModels.Describe(_status.ClientName, _status.ClientModel);

    private bool _keepingAwake;

    /// <summary>Touching only the iPad looks like an idle PC to Windows, which then dims, locks or sleeps.</summary>
    private void KeepAwake(bool on)
    {
        if (on == _keepingAwake || App.ScreenshotMode) return;
        _keepingAwake = on;
        Native.KeepAwake(on);
    }

    private void UpdateStatusUi()
    {
        var s = _activeSettings ?? _settings;
        var name = s.DeviceName.Trim() + (s.HideHostName ? "" : "@" + Environment.MachineName);
        var state = _status.State;
        var music = !_nowPlaying.IsEmpty;

        if (state != _lastState)
        {
            var wasConnected = _lastState is ReceiverState.Connected or ReceiverState.Mirroring;
            var isConnected = state is ReceiverState.Connected or ReceiverState.Mirroring;
            if (s.ConnectSound && !wasConnected && isConnected) Sounds.Connected();
            if (s.ConnectSound && wasConnected && !isConnected) Sounds.Disconnected();
            if (_lastState == ReceiverState.Mirroring && _mirroringSince is { } since && !App.ScreenshotMode &&
                SupportPrompt.SessionEnded(_settings, DateTime.Now - since))
            {
                TrySaveSettings();
                ShowSupportCard();
            }
            else if (_lastState == ReceiverState.Mirroring) TrySaveSettings();
            _mirroringSince = state == ReceiverState.Mirroring ? DateTime.Now : null;
            _lastState = state;
            if (!isConnected && wasConnected && !_nowPlaying.IsEmpty)
            {
                ClearNowPlaying(); // calls back into UpdateStatusUi
                return;
            }
            UpdateStatsText();
        }

        KeepAwake(state == ReceiverState.Mirroring && _settings.KeepAwake);

        if (_askingAbout == null && DevicePrompt.Visibility == Visibility.Visible &&
            state is ReceiverState.Connected or ReceiverState.Mirroring)
            DevicePrompt.Visibility = Visibility.Collapsed;

        var color = state switch
        {
            ReceiverState.Waiting => Color.FromRgb(0x63, 0x66, 0xFF),
            ReceiverState.Connected when music => Color.FromRgb(0x3D, 0xDC, 0x97),
            ReceiverState.Starting or ReceiverState.Connected => Color.FromRgb(0xF5, 0xB8, 0x3D),
            ReceiverState.Mirroring => Color.FromRgb(0x3D, 0xDC, 0x97),
            _ => Color.FromRgb(0x66, 0x6E, 0x82),
        };
        var stopped = state == ReceiverState.Stopped;
        // Stopped is a hollow ring: "off", not "a grey kind of on".
        StatusDot.Fill = stopped ? Brushes.Transparent : new SolidColorBrush(color);
        StatusDot.Stroke = new SolidColorBrush(color);
        StatusHalo.Fill = new SolidColorBrush(color);
        // Gentle pulse while waiting for the iPad, steady otherwise.
        if (state == ReceiverState.Waiting)
        {
            StatusHalo.BeginAnimation(OpacityProperty, new DoubleAnimation(0.08, 0.35, TimeSpan.FromSeconds(1.1))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase(),
            });
        }
        else
        {
            StatusHalo.BeginAnimation(OpacityProperty, null);
            StatusHalo.Opacity = stopped ? 0 : 0.22;
        }

        if (state != ReceiverState.Mirroring && !App.ScreenshotMode) StopDrawing();
        var recording = _recording.CurrentFile != null ? ", recording" : "";
        (StatusText.Text, StatusDetail.Text) = state switch
        {
            ReceiverState.Stopped => ("Receiver is off", "Start it to connect your iPad."),
            ReceiverState.Starting => ("Starting…", "Getting the receiver ready."),
            ReceiverState.Waiting => ("Waiting for your iPad", $"Visible as {name}"),
            ReceiverState.Connected when music => (ClientLabel, "Playing music"),
            ReceiverState.Connected => ("Connecting…", ClientLabel),
            ReceiverState.Mirroring when _status.PlayingVideo => (ClientLabel, "Playing a video from an app"),
            ReceiverState.Mirroring => (ClientLabel, $"Mirroring in {_status.Codec}{recording}"),
            _ => (state.ToString(), ""),
        };

        var running = state != ReceiverState.Stopped;
        StartStopIcon.Text = running ? "\uE71A" : "\uE768";
        StartStopLabel.Text = running ? "Stop receiver" : "Start receiver";
        StartStopButton.Background = (Brush)FindResource(running ? "Field" : "Signature");
        ScreenshotButton.IsEnabled = state == ReceiverState.Mirroring;

        StepName.Text = name;
        ConnectSteps.Visibility = state is ReceiverState.Stopped or ReceiverState.Waiting
            ? Visibility.Visible : Visibility.Collapsed;
        (PlaceholderTitle.Text, PlaceholderText.Text) = state switch
        {
            ReceiverState.Stopped => ("Your iPad, on this screen", "Start the receiver, then on your iPad:"),
            ReceiverState.Starting => ("Starting…", ""),
            ReceiverState.Waiting => ("Connect from your iPad", ""),
            ReceiverState.Connected => ($"{ClientLabel} is connecting…", ""),
            ReceiverState.Mirroring when s.ObsRtpOutput => ("Sending video to OBS",
                $"UDP port {s.ObsRtpPort}. Audio plays here." + (s.RecordToMp4 ? " Recording to MP4." : "")),
            ReceiverState.Mirroring when !s.EmbedVideo => ("Mirroring in a separate window",
                "Alt+Enter in that window toggles fullscreen."),
            ReceiverState.Mirroring when _status.PlayingVideo => ("Loading the video", "PadCast downloads it from the internet."),
            ReceiverState.Mirroring => ("Mirroring", "Waiting for the video window…"),
            _ => ("", ""),
        };

        PlaceholderText.Visibility = PlaceholderText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        StatusText.ToolTip = state is ReceiverState.Connected or ReceiverState.Mirroring
            ? DeviceModels.Name(_status.ClientModel) : null;
        Title = state == ReceiverState.Mirroring
            ? $"PadCast – {ClientLabel}" + (s.RecordToMp4 ? " (recording)" : "")
            : "PadCast";
        _popOut?.SetHeader(
            state == ReceiverState.Mirroring ? ClientLabel : "PadCast",
            state switch
            {
                ReceiverState.Stopped => "The receiver is stopped.",
                ReceiverState.Mirroring when !s.EmbedVideo || s.ObsRtpOutput =>
                    "The video isn't shown in PadCast (see Settings > Video and Recording).",
                _ => "Waiting for video…",
            });

        UpdateVideoVisibility();
        UpdateTray();
    }
}
