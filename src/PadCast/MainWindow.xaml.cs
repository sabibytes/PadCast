using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using PadCast.Core;
using PadCast.Interop;
using PadCast.Services;

namespace PadCast;

public partial class MainWindow : Window
{
    private const int MaxLogLines = 3000;

    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PadCast", "settings.json");

    private ReceiverSettings _settings;
    private readonly UxPlayRunner _runner = new();
    private readonly ReceiverStatus _status = new();
    private readonly ConcurrentQueue<string> _pendingLines = new();
    private readonly DispatcherTimer _logTimer;
    private readonly DispatcherTimer _windowTimer;
    private readonly WindowHotkeys _hotkeys;
    private readonly AppAudioVolume _audio = new();
    private readonly DispatcherTimer _volumeTimer;

    /// <summary>Settings the running receiver was started with (to show the right hints).</summary>
    private ReceiverSettings? _activeSettings;
    private bool _loadingUi;
    private bool _cleanView;
    private bool _logVisible = true;
    private GridLength _savedLogHeight = new(180);
    private WindowState _savedState;

    public MainWindow()
    {
        InitializeComponent();
        _settings = ReceiverSettings.Load(SettingsPath);
        if (string.IsNullOrWhiteSpace(_settings.RecordingFolder))
            _settings.RecordingFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "PadCast");

        _logTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background,
            (_, _) => FlushLog(), Dispatcher);
        _windowTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Normal,
            (_, _) => TrackVideoWindow(), Dispatcher) { IsEnabled = false };
        // UxPlay only gets a Windows audio session once the iPad sends sound (and a new one per
        // connection), so keep applying the chosen volume while the receiver runs.
        _volumeTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(1500), DispatcherPriority.Background,
            (_, _) => ApplyVolume(), Dispatcher) { IsEnabled = false };

        _runner.OutputLine += line => _pendingLines.Enqueue(line);
        _runner.Exited += code => Dispatcher.BeginInvoke(() => OnReceiverExited(code));
        _status.Changed += UpdateStatusUi;

        Loaded += (_, _) =>
        {
            LoadToUi();
            UpdateStatusUi();
            VersionText.Text = "v" + (typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "?");
            Log("PadCast ready. Press Start (F5).");
            if (FindUxPlay() == null)
                Log("! uxplay.exe not found. Download the full PadCast release, or run setup\\Install-UxPlay.ps1.");
        };
        SourceInitialized += (_, _) => Native.UseDarkTitleBar(new WindowInteropHelper(this).Handle);
        PreviewKeyDown += OnKey;
        _hotkeys = new WindowHotkeys(this);
        _hotkeys.Add(Key.F5, false, ToggleReceiver);
        _hotkeys.Add(Key.F11, false, () => SetCleanView(!_cleanView));
        _hotkeys.Add(Key.Escape, false, () => SetCleanView(false), () => _cleanView);
        _hotkeys.Add(Key.L, true, () => SetLogVisible(!_logVisible));
        _hotkeys.Add(Key.M, true, ToggleMute);
        Closing += (_, _) =>
        {
            ReadFromUi();
            TrySaveSettings();
            _runner.Stop();
        };
    }

    // ================= Start / stop =================

    private void StartStop_Click(object sender, RoutedEventArgs e) => ToggleReceiver();

    private void ToggleReceiver()
    {
        if (_runner.IsRunning) StopReceiver();
        else StartReceiver();
    }

    private void StartReceiver()
    {
        ReadFromUi();
        var errors = UxPlayArguments.Validate(_settings);
        if (errors.Count > 0)
        {
            MessageBox.Show(this, string.Join("\n", errors), "PadCast", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var exe = FindUxPlay();
        if (exe == null)
        {
            MessageBox.Show(this,
                "uxplay.exe wasn't found.\n\nDownload the full PadCast release from GitHub (it includes UxPlay), " +
                "or run setup\\Install-UxPlay.ps1, or choose uxplay.exe under Advanced.",
                "PadCast", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_settings.RecordToMp4)
        {
            try { Directory.CreateDirectory(_settings.RecordingFolder); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Can't create the recordings folder:\n" + ex.Message, "PadCast");
                return;
            }
        }

        OfferFirewallRuleOnce(exe);
        TrySaveSettings();
        var args = UxPlayArguments.Build(_settings, DateTime.Now);
        Log($"> {exe} {UxPlayArguments.ToDisplayString(args)}");

        _activeSettings = _settings.Clone();
        _status.OnProcessStarted();
        try
        {
            _runner.Start(exe, args);
        }
        catch (Exception ex)
        {
            Log("! Could not start UxPlay: " + ex.Message);
            _status.OnProcessExited();
            _activeSettings = null;
            return;
        }

        _windowTimer.IsEnabled = _settings.EmbedVideo && !_settings.ObsRtpOutput;
        _volumeTimer.IsEnabled = _settings.AudioEnabled;
        SetRestartHint(false);
        UpdateStatusUi();
    }

    private void StopReceiver()
    {
        _windowTimer.IsEnabled = false;
        _volumeTimer.IsEnabled = false;
        Video.Release();
        _runner.Stop();
        FlushLog();
        Log("Receiver stopped.");
        _status.OnProcessExited();
        _activeSettings = null;
        SetRestartHint(false);
        UpdateStatusUi();
    }

    private void OnReceiverExited(int? exitCode)
    {
        if (exitCode == null) return; // we stopped it ourselves
        FlushLog();
        _windowTimer.IsEnabled = false;
        _volumeTimer.IsEnabled = false;
        Video.ForgetDeadChild();
        Video.Release();
        Log($"! UxPlay stopped unexpectedly (exit code {exitCode}).");
        Log("! Check the lines above. Missing GStreamer plugins? Re-download PadCast or re-run setup\\Install-UxPlay.ps1. " +
            "Renderer crash? Try Direct3D 11 under Advanced.");
        _status.OnProcessExited();
        _activeSettings = null;
        UpdateStatusUi();
    }

    /// <summary>
    /// The first time a given uxplay.exe is started, offer to add the firewall rule.
    /// Without it, Windows blocks the iPad's connection (or shows its own confusing prompt).
    /// </summary>
    private void OfferFirewallRuleOnce(string exe)
    {
        if (string.Equals(_settings.FirewallPromptedFor, exe, StringComparison.OrdinalIgnoreCase)) return;
        _settings.FirewallPromptedFor = exe;

        var answer = MessageBox.Show(this,
            "Windows Firewall has to allow PadCast's AirPlay receiver, or your iPad won't be able to connect.\n\n" +
            "Add the firewall rule now? Windows will ask for administrator permission.\n\n" +
            "(You can do this later under Advanced → Allow through Windows Firewall.)",
            "PadCast – first start", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Yes) AddFirewallRule(exe);
    }

    private void AddFirewallRule(string exe)
    {
        Log(FirewallHelper.AddRule(exe)
            ? $"Firewall rule \"{FirewallHelper.RuleName}\" added for Private networks."
            : "! Firewall rule was not added (prompt cancelled or failed).");
        Log("Tip: your network must be set to Private in Windows settings, not Public.");
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_runner.IsRunning) StopReceiver();
        StartReceiver();
    }

    private string? FindUxPlay() =>
        UxPlayLocator.Find(UxPlayPathBox.Text.Trim(), AppContext.BaseDirectory);

    // ================= Embedded video =================

    private void TrackVideoWindow()
    {
        Video.ForgetDeadChild();
        if (!Video.HasLiveChild && _runner.ProcessId is int pid)
        {
            var windows = Native.FindProcessWindows(pid);
            if (windows.Count > 0)
            {
                Video.Visibility = Visibility.Visible;
                Video.UpdateLayout();
                if (Video.Adopt(windows[0]))
                    Log("Video window embedded.");
            }
        }
        UpdateVideoVisibility();
    }

    private void UpdateVideoVisibility()
    {
        var showVideo = Video.HasLiveChild;
        Video.Visibility = showVideo ? Visibility.Visible : Visibility.Collapsed;
        Placeholder.Visibility = showVideo ? Visibility.Collapsed : Visibility.Visible;
    }

    // ================= Status UI =================

    private void UpdateStatusUi()
    {
        var s = _activeSettings ?? _settings;
        var name = s.DeviceName.Trim() + (s.HideHostName ? "" : "@" + Environment.MachineName);
        var state = _status.State;

        var color = state switch
        {
            ReceiverState.Waiting => Color.FromRgb(0x5B, 0x8D, 0xEF),
            ReceiverState.Starting or ReceiverState.Connected => Color.FromRgb(0xF2, 0xB8, 0x4B),
            ReceiverState.Mirroring => Color.FromRgb(0x3D, 0xD6, 0x8C),
            _ => Color.FromRgb(0x5D, 0x61, 0x6C),
        };
        StatusDot.Fill = new SolidColorBrush(color);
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
            StatusHalo.Opacity = state == ReceiverState.Stopped ? 0.12 : 0.22;
        }

        var recording = s.RecordToMp4 ? " · Recording" : "";
        (StatusText.Text, StatusDetail.Text) = state switch
        {
            ReceiverState.Stopped => ("Stopped", "Press Start to go live"),
            ReceiverState.Starting => ("Starting…", "Launching UxPlay"),
            ReceiverState.Waiting => ("Ready", $"Visible as {name}"),
            ReceiverState.Connected => ("Connecting…", _status.ClientName ?? "iPad"),
            ReceiverState.Mirroring => (_status.ClientName ?? "iPad",
                $"Mirroring · {_status.Codec}{recording}"),
            _ => (state.ToString(), ""),
        };

        var running = state != ReceiverState.Stopped;
        StartStopIcon.Text = running ? "\uE71A" : "\uE768";
        StartStopLabel.Text = running ? "Stop receiver" : "Start receiver";
        StartStopButton.Background = running
            ? new SolidColorBrush(Color.FromRgb(0x33, 0x35, 0x3F))
            : (Brush)FindResource("Accent");

        StepName.Text = name;
        ConnectSteps.Visibility = state is ReceiverState.Stopped or ReceiverState.Waiting
            ? Visibility.Visible : Visibility.Collapsed;
        (PlaceholderTitle.Text, PlaceholderText.Text) = state switch
        {
            ReceiverState.Stopped => ("Ready when you are", "Press Start, then connect from your iPad."),
            ReceiverState.Starting => ("Starting…", ""),
            ReceiverState.Waiting => ("Waiting for your iPad", "PadCast is visible on your network."),
            ReceiverState.Connected => ($"{_status.ClientName} is connecting…", ""),
            ReceiverState.Mirroring when s.ObsRtpOutput => ("Sending video to OBS",
                $"UDP port {s.ObsRtpPort}. Audio plays here." + (s.RecordToMp4 ? " Recording to MP4." : "")),
            ReceiverState.Mirroring when !s.EmbedVideo => ("Mirroring in a separate window",
                "Alt+Enter in that window toggles fullscreen."),
            ReceiverState.Mirroring => ("Mirroring", "Waiting for the video window…"),
            _ => ("", ""),
        };

        Title = state == ReceiverState.Mirroring
            ? $"PadCast – {_status.ClientName}" + (s.RecordToMp4 ? " (recording)" : "")
            : "PadCast";

        UpdateVideoVisibility();
    }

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
        if (_runner.ProcessId is int pid)
            _audio.Apply(pid, _settings.Volume / 100f, _settings.Muted);
    }

    // ================= Log =================

    private void Log(string text) => AddLogLine($"{DateTime.Now:HH:mm:ss}  {text}");

    private void FlushLog()
    {
        if (_pendingLines.IsEmpty) return;
        var stamp = DateTime.Now.ToString("HH:mm:ss");
        while (_pendingLines.TryDequeue(out var line))
        {
            if (line.Length == 0) continue;
            var isError = _status.ProcessLine(line);
            AddLogLine($"{stamp}  {(isError ? "! " : "")}{line}", scroll: false);
        }
        ScrollLogToEnd();
    }

    private void AddLogLine(string line, bool scroll = true)
    {
        LogList.Items.Add(line);
        while (LogList.Items.Count > MaxLogLines) LogList.Items.RemoveAt(0);
        if (scroll) ScrollLogToEnd();
    }

    private void ScrollLogToEnd()
    {
        if (LogList.Items.Count > 0) LogList.ScrollIntoView(LogList.Items[^1]);
    }

    private void CopyLog_Click(object sender, RoutedEventArgs e) =>
        Clipboard.SetText(string.Join(Environment.NewLine, LogList.Items.Cast<string>()));

    private void ClearLog_Click(object sender, RoutedEventArgs e) => LogList.Items.Clear();

    // ================= Settings <-> UI =================

    private void LoadToUi()
    {
        _loadingUi = true;
        var s = _settings;
        DeviceNameBox.Text = s.DeviceName;
        HideHostCheck.IsChecked = s.HideHostName;
        QualityCombo.SelectedIndex = (int)s.Quality;
        CustomWidthBox.Text = s.CustomWidth.ToString();
        CustomHeightBox.Text = s.CustomHeight.ToString();
        CustomFpsBox.Text = s.CustomFps.ToString();
        CustomHevcCheck.IsChecked = s.CustomHevc;
        AudioCheck.IsChecked = s.AudioEnabled;
        LowLatencyCheck.IsChecked = s.LowLatency;
        RecordCheck.IsChecked = s.RecordToMp4;
        RecordFolderBox.Text = s.RecordingFolder;
        ObsCheck.IsChecked = s.ObsRtpOutput;
        ObsPortBox.Text = s.ObsRtpPort.ToString();
        UxPlayPathBox.Text = s.UxPlayPath;
        SinkCombo.SelectedIndex = (int)s.VideoSink;
        EmbedCheck.IsChecked = s.EmbedVideo;
        FixedPortsCheck.IsChecked = s.FixedPorts;
        StatsCheck.IsChecked = s.ShowStreamStats;
        PinBox.Text = s.Pin;
        ExtraArgsBox.Text = s.ExtraArguments;
        VolumeSlider.Value = Math.Clamp(s.Volume, 0, 100);
        _loadingUi = false;
        UpdateVolumeUi();
        UpdateAudioCard();
        UpdateQualityUi();
        UpdateUxPlayFound();
    }

    private void ReadFromUi()
    {
        var s = _settings;
        s.DeviceName = DeviceNameBox.Text.Trim();
        s.HideHostName = HideHostCheck.IsChecked == true;
        s.Quality = (QualityPreset)Math.Max(0, QualityCombo.SelectedIndex);
        s.CustomWidth = ParseInt(CustomWidthBox.Text, s.CustomWidth);
        s.CustomHeight = ParseInt(CustomHeightBox.Text, s.CustomHeight);
        s.CustomFps = ParseInt(CustomFpsBox.Text, s.CustomFps);
        s.CustomHevc = CustomHevcCheck.IsChecked == true;
        s.AudioEnabled = AudioCheck.IsChecked == true;
        s.LowLatency = LowLatencyCheck.IsChecked == true;
        s.RecordToMp4 = RecordCheck.IsChecked == true;
        s.RecordingFolder = RecordFolderBox.Text.Trim();
        s.ObsRtpOutput = ObsCheck.IsChecked == true;
        s.ObsRtpPort = ParseInt(ObsPortBox.Text, s.ObsRtpPort);
        s.UxPlayPath = UxPlayPathBox.Text.Trim();
        s.VideoSink = (VideoSink)Math.Max(0, SinkCombo.SelectedIndex);
        s.EmbedVideo = EmbedCheck.IsChecked == true;
        s.FixedPorts = FixedPortsCheck.IsChecked == true;
        s.ShowStreamStats = StatsCheck.IsChecked == true;
        s.Pin = PinBox.Text.Trim();
        s.ExtraArguments = ExtraArgsBox.Text.Trim();
    }

    private static int ParseInt(string text, int fallback) =>
        int.TryParse(text.Trim(), out var v) ? v : fallback;

    private void TrySaveSettings()
    {
        try { _settings.Save(SettingsPath); }
        catch (Exception ex) { Log("! Could not save settings: " + ex.Message); }
    }

    private void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        if (ReferenceEquals(sender, UxPlayPathBox)) UpdateUxPlayFound();
        if (ReferenceEquals(sender, AudioCheck)) UpdateAudioCard();
        if (_runner.IsRunning) SetRestartHint(true);
    }

    private void Quality_Changed(object sender, SelectionChangedEventArgs e)
    {
        UpdateQualityUi();
        Setting_Changed(sender, e);
    }

    private void UpdateQualityUi()
    {
        if (CustomPanel == null) return;
        var preset = (QualityPreset)Math.Max(0, QualityCombo.SelectedIndex);
        CustomPanel.Visibility = preset == QualityPreset.Custom ? Visibility.Visible : Visibility.Collapsed;
        QualityHint.Text = preset switch
        {
            QualityPreset.Standard => "Most compatible. Fine on any Wi-Fi.",
            QualityPreset.High => "Sharp and smooth. Good 5 GHz Wi-Fi or Ethernet.",
            QualityPreset.Native => "Full iPad resolution. Use Ethernet (USB-C adapter on the iPad) for best results.",
            _ => "The iPad treats these as a request and may pick something lower.",
        };
    }

    private void UpdateUxPlayFound()
    {
        var found = FindUxPlay();
        UxPlayFoundText.Text = found == null
            ? "Not found – download the full release or run setup\\Install-UxPlay.ps1"
            : (UxPlayEnvironment.IsBundled(found, AppContext.BaseDirectory) ? "Using the bundled UxPlay" : "Using " + found);
    }

    private void UpdateAudioCard()
    {
        var on = AudioCheck.IsChecked == true;
        VolumeCard.IsEnabled = on;
        VolumeCard.ToolTip = on ? null : "Audio is turned off under Audio & latency";
    }

    private void SetRestartHint(bool show)
    {
        RestartHint.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    // ================= Buttons =================

    private void BrowseRecording_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Folder for recordings" };
        if (Directory.Exists(RecordFolderBox.Text)) dlg.InitialDirectory = RecordFolderBox.Text;
        if (dlg.ShowDialog(this) == true) RecordFolderBox.Text = dlg.FolderName;
    }

    private void BrowseUxPlay_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Find uxplay.exe", Filter = "uxplay.exe|uxplay.exe|Programs|*.exe" };
        if (dlg.ShowDialog(this) == true) UxPlayPathBox.Text = dlg.FileName;
    }

    private void OpenRecordings_Click(object sender, RoutedEventArgs e)
    {
        var folder = RecordFolderBox.Text.Trim();
        if (folder.Length == 0) return;
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
    }

    private void CopyObs_Click(object sender, RoutedEventArgs e)
    {
        ReadFromUi();
        Clipboard.SetText(UxPlayArguments.ObsPipeline(_settings));
        Log("OBS pipeline copied: " + UxPlayArguments.ObsPipeline(_settings));
    }

    private void Firewall_Click(object sender, RoutedEventArgs e)
    {
        var exe = FindUxPlay();
        if (exe == null)
        {
            MessageBox.Show(this, "Find uxplay.exe first.", "PadCast");
            return;
        }
        _settings.FirewallPromptedFor = exe;
        AddFirewallRule(exe);
    }

    // ================= View: clean view + log =================

    private void CleanView_Click(object sender, RoutedEventArgs e) => SetCleanView(!_cleanView);

    private void ToggleLog_Click(object sender, RoutedEventArgs e) => SetLogVisible(!_logVisible);

    private void SetCleanView(bool on)
    {
        if (on == _cleanView) return;
        _cleanView = on;
        if (on)
        {
            _savedState = WindowState;
            SidebarColumn.Width = new GridLength(0);
            Sidebar.Visibility = Visibility.Collapsed;
            ShowLogRows(false);
            WindowState = WindowState.Normal; // needed so a borderless maximize covers the taskbar
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            WindowState = _savedState;
            SidebarColumn.Width = new GridLength(340);
            Sidebar.Visibility = Visibility.Visible;
            ShowLogRows(_logVisible);
        }
        _hotkeys.Refresh();
    }

    private void SetLogVisible(bool visible)
    {
        _logVisible = visible;
        LogToggleLabel.Text = visible ? "Hide log" : "Show log";
        if (!_cleanView) ShowLogRows(visible);
    }

    private void ShowLogRows(bool visible)
    {
        if (!visible && LogRow.Height.Value > 0) _savedLogHeight = LogRow.Height;
        LogRow.MinHeight = visible ? 80 : 0;
        LogRow.Height = visible ? _savedLogHeight : new GridLength(0);
        SplitterRow.Height = new GridLength(visible ? 4 : 0);
        LogPanel.Visibility = Splitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        switch (key)
        {
            case Key.F5:
                ToggleReceiver();
                e.Handled = true;
                break;
            case Key.F11:
                SetCleanView(!_cleanView);
                e.Handled = true;
                break;
            case Key.Escape when _cleanView:
                SetCleanView(false);
                e.Handled = true;
                break;
            case Key.L when Keyboard.Modifiers == ModifierKeys.Control:
                SetLogVisible(!_logVisible);
                e.Handled = true;
                break;
            case Key.M when Keyboard.Modifiers == ModifierKeys.Control:
                ToggleMute();
                e.Handled = true;
                break;
        }
    }
}
