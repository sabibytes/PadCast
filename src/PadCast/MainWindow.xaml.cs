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

public partial class MainWindow : Window, QuickStartWindow.IHost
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
    private readonly HotkeyManager _hotkeys;
    private readonly AppAudioVolume _audio = new();
    private readonly DispatcherTimer _volumeTimer;
    private readonly DispatcherTimer _tickTimer;
    private readonly DispatcherTimer _toastTimer;
    private readonly StreamStats _stats = new();
    private readonly RecordingTracker _recording = new();
    private DateTime _diskCheckedAt;
    private bool _diskWarned;
    private readonly Version _version;
    private readonly bool _isUpgrade;
    private readonly Dictionary<Ellipse, string> _badges;

    private static readonly string NowPlayingDir = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PadCast", "nowplaying");
    private static readonly string CoverArtFile = System.IO.Path.Combine(NowPlayingDir, "cover.jpg");
    private static readonly string MetadataFile = System.IO.Path.Combine(NowPlayingDir, "song.txt");

    private PopOutWindow? _popOut;
    private string? _renamedTo;
    private TrayIcon? _tray;
    private bool _quitting;
    private bool _toldAboutTray;
    private ReceiverState _lastState = ReceiverState.Stopped;
    private DateTime? _mirroringSince;
    private NowPlaying _nowPlaying = new(null, null, null);
    private DateTime _musicIgnoreBeforeUtc = DateTime.MaxValue;
    private DateTime _metaStamp, _coverStamp;
    private ReleaseInfo? _offeredRelease;
    private readonly RestartPolicy _restartPolicy = new();
    private string? _lastScreenshot;
    private KnownDevice? _askingAbout;
    private readonly HashSet<string> _notNow = new();
    private bool _closing;

    /// <summary>Settings the running receiver was started with (to show the right hints).</summary>
    private ReceiverSettings? _activeSettings;
    private bool _loadingUi;
    private bool _cleanView;
    private bool _logVisible;
    private GridLength _savedLogHeight = new(180);
    private WindowState _savedState;

    public MainWindow()
    {
        InitializeComponent();
        var v = typeof(MainWindow).Assembly.GetName().Version ?? new Version(0, 0, 0);
        _version = new Version(v.Major, v.Minor, Math.Max(0, v.Build));

        var hadSettings = File.Exists(SettingsPath);
        _settings = ReceiverSettings.Load(SettingsPath);
        var lastSeen = AppUpdate.ParseVersion(_settings.LastSeenVersion);
        _isUpgrade = hadSettings && (lastSeen == null || lastSeen < _version);
        _badges = new Dictionary<Ellipse, string>
        {
            [SettingsBadge] = "0.3.0:settings",
            [PopOutBadge] = "0.3.0:popout",
            [ScreenshotBadge] = "0.3.0:screenshot",
        };
        if (!hadSettings)
        {
            // Brand-new install: everything is new, so no "new" dots and no "What's new".
            _settings.LastSeenVersion = _version.ToString(3);
            _settings.SeenBadges.AddRange(_badges.Values);
        }
        // The quick start guide is for new installs; people who used PadCast before know the way.
        else _settings.QuickStartDone = true;

        // Every PC needs its own name: two receivers called "PadCast" confuse iPads (see ReceiverName).
        if (!_settings.UniqueNameChecked && !App.ScreenshotMode)
        {
            _settings.UniqueNameChecked = true;
            if (_settings.DeviceName.Trim() == ReceiverName.OldDefault)
            {
                _settings.DeviceName = ReceiverName.Suggest(Native.UserDisplayName(), Environment.UserName, Environment.MachineName);
                _renamedTo = _settings.DeviceName;
            }
        }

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

        _tickTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background,
            (_, _) => { PollNowPlaying(); UpdateStatsText(); UpdateRecordingUi(); ProbeNetwork(); }, Dispatcher) { IsEnabled = false };
        _toastTimer = new DispatcherTimer(TimeSpan.FromSeconds(6), DispatcherPriority.Background,
            (_, _) => HideToast(), Dispatcher) { IsEnabled = false };
        _stats.Updated += UpdateStatsText;
        _recording.Saved += OnRecordingSaved;
        _recording.Changed += () => { UpdateRecordingUi(); UpdateStatusUi(); };

        _runner.OutputLine += line => _pendingLines.Enqueue(line);
        _runner.Exited += code => Dispatcher.BeginInvoke(() => OnReceiverExited(code));
        _status.Changed += UpdateStatusUi;
        _status.NameClash += name => Dispatcher.BeginInvoke(() => ShowNameClash(name));
        _status.VideoSizeChanged += () => Dispatcher.BeginInvoke(FitToVideo, DispatcherPriority.Background);
        // Predict UxPlay's decision with the settings the receiver was started with.
        // Predicts UxPlay's answer: the live list with PadCast's UxPlay, the start-up list otherwise.
        _status.Admits = id => DeviceAccess.Admits(_status.LiveControls ? _settings : _activeSettings ?? _settings, id);
        _status.DeviceRefused += OnDeviceRefused;

        if (App.Autostarted) WindowState = WindowState.Minimized;
        Loaded += (_, _) => OnLoaded();
        SourceInitialized += (_, _) => Native.UseDarkTitleBar(new WindowInteropHelper(this).Handle);
        PreviewKeyDown += OnKey;

        _hotkeys = new HotkeyManager(this)
        {
            Bindings = () => _settings.KeyBindings,
            Global = _settings.GlobalHotkeys,
        };
        _hotkeys.Bind(HotkeyAction.StartStop, ToggleReceiver);
        _hotkeys.Bind(HotkeyAction.CleanView, () => SetCleanView(!_cleanView));
        _hotkeys.Bind(HotkeyAction.PopOut, TogglePopOut);
        _hotkeys.Bind(HotkeyAction.AlwaysOnTop, () => _popOut?.TogglePin());
        _hotkeys.Bind(HotkeyAction.Screenshot, TakeScreenshot);
        _hotkeys.Bind(HotkeyAction.Mute, ToggleMute);
        _hotkeys.Bind(HotkeyAction.VolumeUp, () => NudgeVolume(+5));
        _hotkeys.Bind(HotkeyAction.VolumeDown, () => NudgeVolume(-5));
        _hotkeys.Bind(HotkeyAction.ToggleLog, () => SetLogVisible(!_logVisible));
        _hotkeys.BindFixed(new Hotkey(HotkeyModifiers.None, "Escape"), () => SetCleanView(false), () => _cleanView);

        Closing += (_, e) =>
        {
            // "Close to tray": keep running so the iPad can still connect. Quit from the tray menu.
            if (!_quitting && _tray != null && _settings.CloseToTray && !App.ScreenshotMode)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }
            _closing = true;
            _popOut?.Close();
            ReadFromUi();
            if (!App.ScreenshotMode) TrySaveSettings();
            _runner.Stop();
        };
        Closed += (_, _) => _tray?.Dispose();
        // Signing out or shutting down must really quit, not hide.
        Application.Current.SessionEnding += (_, _) => _quitting = true;
    }

    private void OnLoaded()
    {
        LoadToUi();
        UpdateStatusUi();
        UpdateShortcutHints();
        UpdatePopOutUi();
        SetLogVisible(_settings.ShowLog);
        foreach (var (badge, key) in _badges)
            badge.Visibility = _settings.SeenBadges.Contains(key) ? Visibility.Collapsed : Visibility.Visible;

        Log($"PadCast {_version.ToString(3)} ready. Press Start ({KeyName(HotkeyAction.StartStop, "the button")}).");
        if (FindUxPlay() == null)
            Log("! uxplay.exe not found. Download the full PadCast release, or run setup\\Install-UxPlay.ps1.");

        if (App.ScreenshotMode) return;
        UpdateTray();
        if (_renamedTo != null)
        {
            TrySaveSettings();
            Log($"This PC now shows up as \"{_renamedTo}\" on iPads, so it can't be mixed up with another PC running PadCast. Change it in Settings > Connection.");
        }
        ProbeNetwork(force: true);
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged +=
            (_, _) => Dispatcher.BeginInvoke(() => ProbeNetwork(force: true));
        Activated += (_, _) => ProbeNetwork();
        // Started with Windows and set to live in the tray: stay out of the way.
        if (App.Autostarted && _tray != null && _settings.CloseToTray) Hide();
        if (_settings.StartWithWindows) Autostart.Repair();
        TrySaveSettings();

        // Let the window appear first, then do the things that may pop up or take a moment.
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, async () =>
        {
            if (_isUpgrade && !App.Autostarted) ShowWhatsNewOnce();
            if (!_settings.QuickStartDone && !App.Autostarted && IsVisible) ShowQuickStart(this);
            if (_settings.StartReceiverOnLaunch && !_runner.IsRunning && FindUxPlay() != null) StartReceiver();
            if (_settings.CheckForUpdates && AppUpdate.IsCheckDue(_settings.LastUpdateCheckUtc, DateTime.UtcNow))
                await CheckForUpdatesAsync(manual: false);
        });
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
                "or run setup\\Install-UxPlay.ps1, or choose uxplay.exe in Settings > Advanced.",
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
        var music = PrepareNowPlayingFiles();
        var args = UxPlayArguments.Build(_settings, DateTime.Now,
            music ? CoverArtFile : null, music ? MetadataFile : null);
        _stats.Reset();
        Log($"> {exe} {UxPlayArguments.ToDisplayString(args)}");

        _activeSettings = _settings.Clone();
        _status.OnProcessStarted();
        try
        {
            WriteLiveFiles();
            _runner.Start(exe, args, new Dictionary<string, string>
            {
                [LiveControl.AccessVariable] = AccessFile,
                [LiveControl.ControlVariable] = ControlFile,
            });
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
        _tickTimer.IsEnabled = true;
        SetRestartHint(false);
        UpdateStatusUi();
    }

    private void StopReceiver()
    {
        _windowTimer.IsEnabled = false;
        _volumeTimer.IsEnabled = false;
        _tickTimer.IsEnabled = false;
        Video.Release();
        _popOut?.Video.Release();
        _runner.Stop();
        FlushLog();
        _recording.Finish();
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
        _recording.Finish();
        _windowTimer.IsEnabled = false;
        _volumeTimer.IsEnabled = false;
        _tickTimer.IsEnabled = false;
        Video.ForgetDeadChild();
        Video.Release();
        _popOut?.Video.ForgetDeadChild();
        _popOut?.Video.Release();
        Log($"! UxPlay stopped unexpectedly (exit code {exitCode}).");
        _status.OnProcessExited();
        _activeSettings = null;
        UpdateStatusUi();

        // UxPlay quits on any video error (a game changing the picture can cause one). Start it again so
        // the iPad can simply reconnect, unless it keeps failing right away.
        if (_restartPolicy.TryRestart(DateTime.Now))
        {
            Log("Restarting the receiver so your device can connect again…");
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (!_runner.IsRunning && !_closing) StartReceiver();
            };
            timer.Start();
            return;
        }
        Log("! It keeps stopping, so PadCast leaves it off. Check the lines above. " +
            "Renderer problem? Try Direct3D 11 in Settings > Video. Missing GStreamer files? Re-download PadCast.");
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
            "(You can do this later in Settings > Connection.)",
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
        UxPlayLocator.Find(_settings.UxPlayPath.Trim(), AppContext.BaseDirectory);

    // ================= Embedded video =================

    /// <summary>The host the video should live in: the pop-out window while it's open.</summary>
    private VideoHost ActiveHost => _popOut?.Video ?? Video;

    private bool HasVideo => Video.HasLiveChild || _popOut?.Video.HasLiveChild == true;

    private void TrackVideoWindow()
    {
        Video.ForgetDeadChild();
        _popOut?.Video.ForgetDeadChild();
        if (_popOut is { } pop && Video.HasLiveChild && pop.Video.HasHandle && pop.IsLoaded)
        {
            // Popped out before the video window existed in the pop-out (or the first move failed).
            pop.SetVideoVisible(true);
            pop.Video.UpdateLayout();
            Video.TransferTo(pop.Video);
        }
        if (!HasVideo && _runner.ProcessId is int pid)
        {
            var windows = Native.FindProcessWindows(pid);
            if (windows.Count > 0)
            {
                var host = ActiveHost;
                host.Visibility = Visibility.Visible;
                host.UpdateLayout();
                if (host.Adopt(windows[0]))
                    Log(_popOut != null ? "Video window shown in the pop-out window." : "Video window embedded.");
            }
        }
        UpdateVideoVisibility();
    }

    private void UpdateVideoVisibility()
    {
        var inMain = Video.HasLiveChild;
        var poppedOut = _popOut != null;
        var music = !inMain && !poppedOut && !_nowPlaying.IsEmpty && _status.State != ReceiverState.Mirroring;
        Video.Visibility = inMain ? Visibility.Visible : Visibility.Collapsed;
        PoppedOutPanel.Visibility = !inMain && poppedOut ? Visibility.Visible : Visibility.Collapsed;
        MusicPanel.Visibility = music ? Visibility.Visible : Visibility.Collapsed;
        // The small card is for when the stage shows something else (video, or the video popped out).
        NowPlayingCard.Visibility = !_nowPlaying.IsEmpty && !music ? Visibility.Visible : Visibility.Collapsed;
        Placeholder.Visibility = !inMain && !poppedOut && !music ? Visibility.Visible : Visibility.Collapsed;
        _popOut?.SetVideoVisible(_popOut.Video.HasLiveChild);
    }

    // ================= Pop-out window =================

    private void PopOut_Click(object sender, RoutedEventArgs e)
    {
        MarkBadgeSeen(PopOutBadge);
        TogglePopOut();
    }

    private void PopIn_Click(object sender, RoutedEventArgs e) => _popOut?.Close();

    private void TogglePopOut()
    {
        if (_popOut != null)
        {
            _popOut.Close();
            return;
        }
        if (_cleanView) SetCleanView(false);

        var s = _settings;
        var w = new PopOutWindow
        {
            Width = Math.Max(240, s.PopOutWidth),
            Height = Math.Max(180, s.PopOutHeight),
            Topmost = s.PopOutTopmost,
            LockAspect = s.PopOutLockAspect,
            PinShortcutText = () => KeyName(HotkeyAction.AlwaysOnTop),
            PopInShortcutText = () => KeyName(HotkeyAction.PopOut),
            KeyForwarder = e => _hotkeys.HandleKeyDown(e),
        };
        w.LockAspectChanged += locked =>
        {
            _settings.PopOutLockAspect = locked;
            TrySaveSettings();
        };
        if (IsOnScreen(s.PopOutLeft, s.PopOutTop, w.Width, w.Height))
        {
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Left = s.PopOutLeft;
            w.Top = s.PopOutTop;
        }
        else
        {
            w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        w.UpdatePin();
        w.SetVideoVisible(false);
        w.PoppingIn += () => OnPopOutClosing(w);
        w.ContentRendered += (_, _) =>
        {
            // The pop-out's video host exists now: move the running video over.
            if (!Video.HasLiveChild || _popOut != w) return;
            w.SetVideoVisible(true);
            w.Video.UpdateLayout();
            if (Video.TransferTo(w.Video)) Log("Video popped out.");
            UpdateVideoVisibility();
        };
        _popOut = w;
        UpdateStatusUi(); // sets the pop-out header
        w.Show();
        UpdateVideoVisibility();
        UpdatePopOutUi();
        Dispatcher.BeginInvoke(FitToVideo, DispatcherPriority.Loaded);
    }

    private void OnPopOutClosing(PopOutWindow w)
    {
        var bounds = w.WindowState == WindowState.Normal ? new Rect(w.Left, w.Top, w.Width, w.Height) : w.RestoreBounds;
        _settings.PopOutLeft = bounds.Left;
        _settings.PopOutTop = bounds.Top;
        _settings.PopOutWidth = bounds.Width;
        _settings.PopOutHeight = bounds.Height;
        _settings.PopOutTopmost = w.Topmost;
        _settings.PopOutLockAspect = w.LockAspect;

        if (w.Video.HasLiveChild)
        {
            Video.Visibility = Visibility.Visible;
            Video.UpdateLayout();
            if (w.Video.TransferTo(Video)) Log("Video popped back in.");
        }
        _popOut = null;
        UpdateVideoVisibility();
        UpdatePopOutUi();
        TrySaveSettings();
        if (!_closing) Dispatcher.BeginInvoke(FitToVideo, DispatcherPriority.Loaded);
        if (!_closing && WindowState != WindowState.Minimized) Activate();
    }

    private void UpdatePopOutUi()
    {
        var popped = _popOut != null;
        PopOutIcon.Text = popped ? "\uE73F" : "\uE8A7";
        PopOutLabel.Text = popped ? "Pop in" : "Pop out";
        PopOutButton.ToolTip = (popped
            ? "Put the video back into this window"
            : "Open the video in its own window (you can pin it on top)") + Hint(HotkeyAction.PopOut);
    }

    private static bool IsOnScreen(double left, double top, double width, double height)
    {
        if (double.IsNaN(left) || double.IsNaN(top)) return false;
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        // At least the title bar has to be reachable.
        return screen.IntersectsWith(new Rect(left + 40, top, Math.Max(1, width - 80), 30));
    }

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

    private void ShowToast(string text, bool success, string? path = null)
    {
        ToastText.Text = text;
        ToastButton.Tag = success ? path ?? _lastScreenshot : null;
        ToastButton.Visibility = Visibility.Visible;
        ((TextBlock)((StackPanel)ToastButton.Content).Children[0]).Text = success ? "\uE73E" : "\uE7BA";
        ((TextBlock)((StackPanel)ToastButton.Content).Children[0]).Foreground =
            (Brush)FindResource(success ? "Good" : "Warn");
        _toastTimer.Stop();
        _toastTimer.Start();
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

    private void OnRecordingSaved(string file, DateTime start)
    {
        long size = 0;
        try { size = new FileInfo(file).Length; } catch (Exception) { }
        var length = RecordingTracker.FormatDuration(DateTime.Now - start);
        if (size < 16 * 1024)
        {
            Log($"Recording {Path.GetFileName(file)} is empty (the iPad sent no video).");
            return;
        }
        Log($"Recording saved: {file} ({length}, {RecordingTracker.FormatSize(size)})");
        ShowToast($"Recording saved, {length}. Click to show it.", success: true, path: file);
    }

    private void RecordingPill_Click(object sender, RoutedEventArgs e)
    {
        if (_recording.CurrentFile is { } f) ShowInExplorer(f);
    }

    private static void ShowInExplorer(string path)
    {
        if (File.Exists(path))
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        else if (Path.GetDirectoryName(path) is { } dir && Directory.Exists(dir))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
    }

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

    // ================= Fit the window to the picture =================

    /// <summary>
    /// Gives the video area the picture's shape, so an upright iPhone or a turned iPad fills it.
    /// Keeps the video's height where it fits and the window on its screen; leaves maximized,
    /// full-screen and popped-out windows alone.
    /// </summary>
    private void FitToVideo()
    {
        var (vw, vh) = ((double)_status.VideoWidth, (double)_status.VideoHeight);
        if (vw <= 0 || vh <= 0 || App.ScreenshotMode) return;
        if (LiveControl.SwapsSides(_settings.Rotation)) (vw, vh) = (vh, vw);

        if (_popOut != null)
        {
            // The lock needs the shape even when the window shouldn't resize by itself.
            _popOut.Aspect = vw / vh;
            if (_settings.FitWindowToVideo || _popOut.LockAspect) _popOut.FitTo(vw / vh);
            return;
        }
        if (!_settings.FitWindowToVideo) return;
        if (WindowState != WindowState.Normal || !IsVisible) return;
        if (StageGrid.ActualWidth < 1 || StageGrid.ActualHeight < 1) return;

        var chromeW = ActualWidth - StageGrid.ActualWidth;
        var chromeH = ActualHeight - StageGrid.ActualHeight;
        var area = WorkAreaInDips(this);
        var maxW = area.Width - 16 - chromeW;
        var maxH = area.Height - 16 - chromeH;

        var h = Math.Min(StageGrid.ActualHeight, maxH);
        var w = h * vw / vh;
        if (w > maxW)
        {
            w = maxW;
            h = w * vh / vw;
        }
        var newW = Math.Max(MinWidth, Math.Round(chromeW + w));
        var newH = Math.Max(MinHeight, Math.Round(chromeH + h));
        if (Math.Abs(newW - ActualWidth) < 4 && Math.Abs(newH - ActualHeight) < 4) return;

        // Grow and shrink around the window's centre, then keep it on the screen.
        var left = Left + (ActualWidth - newW) / 2;
        var top = Top + (ActualHeight - newH) / 2;
        Width = newW;
        Height = newH;
        Left = Math.Clamp(left, area.Left, Math.Max(area.Left, area.Right - newW));
        Top = Math.Clamp(top, area.Top, Math.Max(area.Top, area.Bottom - newH));
    }

    /// <summary>The work area (screen minus taskbar) of the monitor a window is on, in WPF units.</summary>
    internal static Rect WorkAreaInDips(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        var px = System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(window);
        return new Rect(px.Left / dpi.DpiScaleX, px.Top / dpi.DpiScaleY, px.Width / dpi.DpiScaleX, px.Height / dpi.DpiScaleY);
    }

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

    // ================= Music mode =================

    /// <summary>Clears old song files and returns whether music mode is on for this start.</summary>
    private bool PrepareNowPlayingFiles()
    {
        ClearNowPlaying();
        if (!_settings.MusicMode || !_settings.AudioEnabled) return false;
        try
        {
            Directory.CreateDirectory(NowPlayingDir);
            File.Delete(CoverArtFile);
            File.Delete(MetadataFile);
            return true;
        }
        catch (Exception ex)
        {
            Log("! Music mode is off for this session: " + ex.Message);
            return false;
        }
    }

    private void PollNowPlaying()
    {
        if (_activeSettings is not { MusicMode: true }) return;
        try
        {
            var meta = new FileInfo(MetadataFile);
            if (meta.Exists && meta.LastWriteTimeUtc != _metaStamp && meta.LastWriteTimeUtc > _musicIgnoreBeforeUtc)
            {
                _metaStamp = meta.LastWriteTimeUtc;
                _nowPlaying = NowPlaying.Parse(ReadShared(MetadataFile) is { } bytes
                    ? System.Text.Encoding.UTF8.GetString(bytes) : null);
                UpdateNowPlayingUi();
            }
            var cover = new FileInfo(CoverArtFile);
            if (cover.Exists && cover.LastWriteTimeUtc != _coverStamp && cover.LastWriteTimeUtc > _musicIgnoreBeforeUtc)
            {
                _coverStamp = cover.LastWriteTimeUtc;
                var image = cover.Length > 0 ? LoadImage(ReadShared(CoverArtFile)) : null;
                NowPlayingCover.Source = NowPlayingSmallCover.Source = image;
            }
        }
        catch (IOException)
        {
            // UxPlay is writing the file right now; try again next second.
        }
    }

    private static byte[]? ReadShared(string path)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var ms = new MemoryStream();
        f.CopyTo(ms);
        return ms.ToArray();
    }

    private static BitmapImage? LoadImage(byte[]? bytes)
    {
        if (bytes == null || bytes.Length < 100) return null; // UxPlay writes a 1-pixel placeholder at first
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = new MemoryStream(bytes);
            image.DecodePixelWidth = 560;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void ClearNowPlaying()
    {
        _musicIgnoreBeforeUtc = DateTime.UtcNow;
        _nowPlaying = new NowPlaying(null, null, null);
        NowPlayingCover.Source = NowPlayingSmallCover.Source = null;
        UpdateNowPlayingUi();
    }

    private void UpdateNowPlayingUi()
    {
        var np = _nowPlaying;
        NowPlayingTitle.Text = MusicTitle.Text = np.Title ?? "Unknown title";
        var by = string.Join(", ", new[] { np.Artist, np.Album }.Where(x => !string.IsNullOrEmpty(x)));
        NowPlayingArtist.Text = MusicArtist.Text = by;
        UpdateStatusUi();
    }

    // ================= Tray =================

    /// <summary>Creates, updates or removes the tray icon to match the settings and the receiver state.</summary>
    private void UpdateTray()
    {
        if (App.ScreenshotMode) return;
        if (!_settings.TrayIcon)
        {
            _tray?.Dispose();
            _tray = null;
            return;
        }
        if (_tray == null)
        {
            _tray = new TrayIcon { MenuFactory = BuildTrayMenu };
            _tray.ShowRequested += ShowFromTray;
        }
        var state = _status.State;
        var recording = _recording.CurrentFile != null;
        var tip = state switch
        {
            ReceiverState.Stopped => "PadCast: receiver is off",
            ReceiverState.Starting => "PadCast: starting",
            ReceiverState.Waiting => "PadCast: waiting for your iPad",
            ReceiverState.Connected => $"PadCast: {ClientLabel} is connecting",
            _ => $"PadCast: mirroring {ClientLabel}" + (recording ? ", recording" : ""),
        };
        Color? dot = state switch
        {
            ReceiverState.Stopped => null,
            _ when recording => Color.FromRgb(0xFF, 0x5C, 0x6C),
            ReceiverState.Mirroring => Color.FromRgb(0x3D, 0xDC, 0x97),
            ReceiverState.Waiting => Color.FromRgb(0x63, 0x66, 0xFF),
            _ => Color.FromRgb(0xF5, 0xB8, 0x3D),
        };
        _tray.SetState(tip, dot);
    }

    private ContextMenu BuildTrayMenu()
    {
        var running = _runner.IsRunning;
        var menu = new ContextMenu();
        menu.Items.Add(TrayItem(running ? "Stop receiver" : "Start receiver", running ? "\uE71A" : "\uE768",
            ToggleReceiver, KeyName(HotkeyAction.StartStop)));
        menu.Items.Add(TrayItem(_popOut != null ? "Put video back" : "Pop out video", "\uE8A7",
            TogglePopOut, KeyName(HotkeyAction.PopOut)));
        var shot = TrayItem("Take screenshot", "\uE722", TakeScreenshot, KeyName(HotkeyAction.Screenshot));
        shot.IsEnabled = _status.State == ReceiverState.Mirroring;
        menu.Items.Add(shot);
        menu.Items.Add(new Separator());
        menu.Items.Add(TrayItem("Show PadCast", "\uE737", ShowFromTray));
        menu.Items.Add(TrayItem("Settings", "\uE713", () =>
        {
            ShowFromTray();
            if (OpenDialog() is { } open) open.Activate(); else OpenSettings("General");
        }));
        menu.Items.Add(new Separator());
        menu.Items.Add(TrayItem("Quit PadCast", "\uE7E8", Quit));
        return menu;
    }

    private MenuItem TrayItem(string header, string glyph, Action action, string keys = "")
    {
        var item = new MenuItem
        {
            Header = header,
            InputGestureText = keys,
            Icon = new TextBlock { Text = glyph, Style = (Style)FindResource("Icon"), FontSize = 13 },
        };
        item.Click += (_, _) => action();
        return item;
    }

    private void HideToTray()
    {
        Hide();
        if (_toldAboutTray) return;
        _toldAboutTray = true;
        _tray?.ShowMessage("PadCast is still running",
            _runner.IsRunning ? "Your iPad can still connect. Quit from this icon's menu."
                              : "Open it again or quit from this icon's menu.");
    }

    private void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private void Quit()
    {
        _quitting = true;
        // A dialog still open would keep its ShowDialog loop running under a closed window.
        foreach (var w in OwnedWindows.OfType<Window>().ToList()) w.Close();
        Close();
    }

    private Window? OpenDialog() => OwnedWindows.OfType<SettingsWindow>().FirstOrDefault();

    // ================= Who can connect =================

    private void OnDeviceRefused(KnownDevice device)
    {
        var name = device.Name.Length > 0 ? device.Name : "A device";
        if (device.Id.Length == 0)
        {
            Log($"! {name} tried to connect without a device ID and was refused.");
            return;
        }
        Log($"{name} ({DeviceModels.Name(device.Model) ?? device.Model}, {device.Id}) tried to connect. It isn't allowed yet.");
        if (_notNow.Contains(device.Id) || _askingAbout?.Id == device.Id) return;
        _askingAbout = device;
        DevicePromptTitle.Text = $"{name} wants to connect";
        var model = DeviceModels.Name(device.Model);
        DevicePromptText.Text = (model != null && model != device.Name ? model + ". " : "") +
                                "Only allow it if you know this device. Anyone on your network can try to connect.";
        DevicePrompt.ToolTip = $"{device.Model} {device.Id}".Trim();
        DevicePromptButtons.Visibility = Visibility.Visible;
        DevicePrompt.Visibility = Visibility.Visible;
        PendingDeviceChanged?.Invoke();
        if ((IsActive && IsVisible) || OwnedWindows.OfType<QuickStartWindow>().Any(w => w.IsActive)) return;
        // Not looking at PadCast: a Windows notification (from the tray icon) and a flashing taskbar button.
        // Allowing happens in PadCast itself, where you see which device it is.
        _tray?.ShowMessage($"{name} wants to connect",
            (model ?? "A device") + " is asking to mirror to this PC. Click to allow or block it.", ShowFromTray);
        if (IsVisible) Native.Flash(new WindowInteropHelper(this).Handle);
    }

    private void DeviceAllow_Click(object sender, RoutedEventArgs e) => AllowPendingDevice();

    public void AllowPendingDevice()
    {
        if (_askingAbout is not { } d) return;
        DeviceAccess.Allow(_settings, d);
        TrySaveSettings();
        Log($"Allowed {d.Name} ({d.Id}).");
        _askingAbout = null;
        // PadCast's UxPlay reads the list on every request. Another build only reads it at start.
        if (_runner.IsRunning && !_status.LiveControls)
        {
            StopReceiver();
            StartReceiver();
        }
        DevicePromptTitle.Text = $"{d.Name} is allowed";
        DevicePromptText.Text = "Choose PadCast in Screen Mirroring on the iPad again.";
        DevicePromptButtons.Visibility = Visibility.Collapsed;
        PendingDeviceChanged?.Invoke();
    }

    private void DeviceBlock_Click(object sender, RoutedEventArgs e) => BlockPendingDevice();

    public void BlockPendingDevice()
    {
        if (_askingAbout is not { } d) return;
        DeviceAccess.Block(_settings, d);
        TrySaveSettings();
        Log($"Blocked {d.Name} ({d.Id}). Unblock it in Settings > Connection.");
        _askingAbout = null;
        DevicePrompt.Visibility = Visibility.Collapsed;
        CheckRestartNeeded();
        PendingDeviceChanged?.Invoke();
    }

    private void DeviceLater_Click(object sender, RoutedEventArgs e)
    {
        if (_askingAbout is { } d) _notNow.Add(d.Id);
        _askingAbout = null;
        DevicePrompt.Visibility = Visibility.Collapsed;
    }

    // ================= Quick start guide =================

    /// <summary>Opens the first-run guide. Finishing or closing it counts as done, so it never opens by itself again.</summary>
    private void ShowQuickStart(Window owner)
    {
        var guide = new QuickStartWindow(this) { Owner = owner };
        _hotkeys.Suspended = true;
        try { guide.ShowDialog(); }
        finally { _hotkeys.Suspended = false; }
        _settings.QuickStartDone = true;
        TrySaveSettings();
    }

    public event Action? PendingDeviceChanged;
    public KnownDevice? PendingDevice => _askingAbout;
    public string DeviceName => _settings.DeviceName.Trim();
    public string ShownName(string deviceName) =>
        deviceName.Trim() + (_settings.HideHostName ? "" : "@" + Environment.MachineName);
    public string? UxPlayPath => FindUxPlay();
    public ReceiverStatus Status => _status;
    public bool IsRunning => _runner.IsRunning;
    void QuickStartWindow.IHost.StartReceiver() => StartReceiver();
    string QuickStartWindow.IHost.KeyName(HotkeyAction action) => KeyName(action);

    public void Rename(string deviceName)
    {
        _settings.DeviceName = deviceName.Trim();
        NameClashCard.Visibility = Visibility.Collapsed;
        TrySaveSettings();
        Log($"This PC now shows up as \"{ShownName(_settings.DeviceName)}\" on iPads.");
        // The name is announced when the receiver starts.
        if (_runner.IsRunning)
        {
            StopReceiver();
            StartReceiver();
        }
        UpdateStatusUi();
    }

    public void MarkFirewallHandled(string uxplayPath) => _settings.FirewallPromptedFor = uxplayPath;

    public LinkAdvice AssessLink(LinkInfo? link)
    {
        if (link != null) _link = link;
        UpdateConnectionUi();
        return NetworkAdvice.Assess(link, (QualityPreset)Math.Max(0, QualityCombo.SelectedIndex), _settings.CustomHeight);
    }

    // ================= Updates =================

    /// <summary>Asks GitHub for the latest release. Shows the banner if there's a newer one. Never installs.</summary>
    private async Task<UpdateCheckResult> CheckForUpdatesAsync(bool manual)
    {
        try
        {
            var latest = await UpdateChecker.GetLatestAsync(_version);
            _settings.LastUpdateCheckUtc = DateTime.UtcNow;
            TrySaveSettings();
            if (latest == null) return new(UpdateOutcome.Failed, "Couldn't read the latest release.");
            // A manual check also offers a version the user skipped before.
            if (AppUpdate.ShouldOffer(latest, _version, manual ? null : _settings.SkippedVersion))
            {
                ShowUpdateBanner(latest);
                return new(UpdateOutcome.Available, $"PadCast {latest.Version.ToString(3)} is available.", latest.Url,
                    UpdateInstaller.CanUpdateInPlace(latest));
            }
            return latest.Version > _version
                ? new(UpdateOutcome.Available, $"PadCast {latest.Version.ToString(3)} is available. You skipped it.", latest.Url)
                : new(UpdateOutcome.UpToDate, $"You're up to date ({_version.ToString(3)}).");
        }
        catch (Exception ex)
        {
            if (manual) Log("! Update check failed: " + ex.Message);
            return new(UpdateOutcome.Failed, "Couldn't reach GitHub. Check your internet connection.");
        }
    }

    private enum UpdateUi { Offered, Working, Failed }

    private UpdateUi _updateUi;
    private CancellationTokenSource? _updateCts;

    private void ShowUpdateBanner(ReleaseInfo release)
    {
        if (_updateUi == UpdateUi.Working) return; // already updating
        _offeredRelease = release;
        SetUpdateUi(UpdateUi.Offered);
        UpdateBanner.Visibility = Visibility.Visible;
    }

    private bool CanSelfUpdate => _offeredRelease != null && (UpdateInstaller.CanUpdateInPlace(_offeredRelease) || _demo != null);

    private void SetUpdateUi(UpdateUi ui, string? title = null, string? hint = null)
    {
        _updateUi = ui;
        var version = _offeredRelease?.Version.ToString(3) ?? "";
        UpdateCloseButton.Visibility = ui == UpdateUi.Working ? Visibility.Collapsed : Visibility.Visible;
        UpdateProgress.Visibility = ui == UpdateUi.Working ? Visibility.Visible : Visibility.Collapsed;
        UpdateNowButton.Visibility = ui == UpdateUi.Working ? Visibility.Collapsed : Visibility.Visible;
        UpdateSecondButton.Visibility = Visibility.Visible;
        UpdateSecondButton.Margin = ui == UpdateUi.Working ? new Thickness(-10, 0, 0, 0) : new Thickness(6, 0, 0, 0);
        UpdateHint.Foreground = (Brush)FindResource(ui == UpdateUi.Failed ? "Text" : "Muted");
        switch (ui)
        {
            case UpdateUi.Offered:
                UpdateText.Text = title ?? $"PadCast {version} is available.";
                var connected = _status.State is ReceiverState.Connected or ReceiverState.Mirroring;
                UpdateHint.Text = hint ?? (!CanSelfUpdate ? "Opens the download page in your browser."
                    : connected ? $"PadCast downloads it and restarts, so {ClientLabel} disconnects for a moment. Your settings stay."
                    : "PadCast downloads it and restarts. Your settings stay.");
                UpdateNowButton.Content = CanSelfUpdate ? "Update now" : "Download";
                UpdateSecondButton.Content = "Skip this version";
                break;
            case UpdateUi.Working:
                UpdateText.Text = title ?? $"Updating to {version}…";
                UpdateHint.Text = hint ?? "";
                UpdateSecondButton.Content = "Cancel";
                break;
            case UpdateUi.Failed:
                UpdateText.Text = title ?? "The update didn't finish.";
                UpdateHint.Text = hint ?? "";
                UpdateNowButton.Content = "Try again";
                UpdateSecondButton.Content = "Download from GitHub";
                break;
        }
    }

    private void UpdateNow_Click(object sender, RoutedEventArgs e) => StartUpdate();

    /// <summary>"Update now": download, check, unpack, then hand over to the new version.</summary>
    public async void StartUpdate()
    {
        var release = _offeredRelease;
        if (release == null || _updateUi == UpdateUi.Working) return;
        UpdateBanner.Visibility = Visibility.Visible;
        if (!UpdateInstaller.CanUpdateInPlace(release))
        {
            WhatsNew.OpenUrl(release.Url);
            UpdateBanner.Visibility = Visibility.Collapsed;
            return;
        }

        using var cts = _updateCts = new CancellationTokenSource();
        SetUpdateUi(UpdateUi.Working, hint: "Starting the download…");
        UpdateProgress.Value = 0;
        var progress = new Progress<UpdateProgress>(ShowUpdateProgress);
        Log($"Updating to {release.Version.ToString(3)}: downloading {release.Package!.Url}");
        try
        {
            var exe = await UpdateInstaller.PrepareAsync(release, progress, cts.Token);
            if (cts.IsCancellationRequested) throw new OperationCanceledException();
            ShowUpdateProgress(new(UpdateStep.Restarting));
            Log("Update checked (SHA-256 matches). Restarting into the new version.");
            UpdateInstaller.Launch(exe);
            Quit();
        }
        catch (OperationCanceledException)
        {
            Log("Update cancelled.");
            SetUpdateUi(UpdateUi.Offered);
        }
        catch (Exception ex)
        {
            Log("! Update failed: " + ex.Message);
            SetUpdateUi(UpdateUi.Failed, hint: ex is UpdateException ? ex.Message : "Something went wrong: " + ex.Message);
        }
        finally
        {
            _updateCts = null;
        }
    }

    private void ShowUpdateProgress(UpdateProgress p)
    {
        if (_updateUi != UpdateUi.Working) return;
        const double mb = 1024 * 1024;
        switch (p.Step)
        {
            case UpdateStep.Downloading:
                UpdateProgress.Value = p.Total > 0 ? (double)p.Done / p.Total : 0;
                UpdateHint.Text = p.Total > 0 ? $"Downloading… {p.Done / mb:0} of {p.Total / mb:0} MB" : "Downloading…";
                break;
            case UpdateStep.Checking:
                UpdateProgress.Value = 1;
                UpdateHint.Text = "Checking the download…";
                break;
            case UpdateStep.Unpacking:
                UpdateHint.Text = "Unpacking…";
                break;
            case UpdateStep.Restarting:
                UpdateHint.Text = "Restarting PadCast…";
                UpdateSecondButton.Visibility = Visibility.Collapsed;
                break;
        }
    }

    private void UpdateSecond_Click(object sender, RoutedEventArgs e)
    {
        switch (_updateUi)
        {
            case UpdateUi.Working:
                _updateCts?.Cancel();
                break;
            case UpdateUi.Failed:
                WhatsNew.OpenUrl(_offeredRelease?.Url ?? AppUpdate.ReleasesPage);
                break;
            default:
                if (_offeredRelease != null) _settings.SkippedVersion = _offeredRelease.Version.ToString(3);
                TrySaveSettings();
                UpdateBanner.Visibility = Visibility.Collapsed;
                break;
        }
    }

    private void UpdateLater_Click(object sender, RoutedEventArgs e) => UpdateBanner.Visibility = Visibility.Collapsed;

    // ================= What's new + "new" dots =================

    private void ShowWhatsNewOnce()
    {
        var version = _version.ToString(3);
        _settings.LastSeenVersion = version;
        TrySaveSettings();
        ShowWhatsNew(this);
    }

    private void ShowWhatsNew(Window owner)
    {
        var version = _version.ToString(3);
        var md = WhatsNew.Load(version);
        if (md == null && WhatsNew.LoadLatest() is { } latest) (version, md) = latest;
        if (md == null)
        {
            WhatsNew.OpenUrl(AppUpdate.ReleasesPage);
            return;
        }
        var w = new WhatsNewWindow(version, md) { Owner = owner };
        _hotkeys.Suspended = true;
        try { w.ShowDialog(); }
        finally { _hotkeys.Suspended = owner is SettingsWindow; }
    }

    private void MarkBadgeSeen(Ellipse badge)
    {
        if (badge.Visibility != Visibility.Visible) return;
        badge.Visibility = Visibility.Collapsed;
        if (_badges.TryGetValue(badge, out var key) && !_settings.SeenBadges.Contains(key))
        {
            _settings.SeenBadges.Add(key);
            TrySaveSettings();
        }
    }

    /// <summary>For CI screenshots: opens one of the other windows without blocking.</summary>
    public Window? OpenForScreenshot(string page)
    {
        var settingsPage = page.StartsWith("settings:", StringComparison.Ordinal) ? page[9..] : "General";
        if (page.StartsWith("settings", StringComparison.Ordinal)) page = "settings";
        switch (page)
        {
            case "settings":
                var settings = new SettingsWindow(_settings, _version, Capitalize(settingsPage)) { Owner = this };
                settings.Show();
                settings.ShowUpdateResult(_demo == "update"
                    ? new(UpdateOutcome.Available, "PadCast 0.7.0 is available.", AppUpdate.ReleasesPage, CanInstall: true)
                    : new(UpdateOutcome.UpToDate, $"You're up to date ({_version.ToString(3)})."));
                settings.Dispatcher.BeginInvoke(() => settings.CheckNowButton.BringIntoView(), DispatcherPriority.Loaded);
                return settings;
            case "whatsnew" when WhatsNew.LoadLatest() is { } latest:
                var notes = new WhatsNewWindow(latest.Version, latest.Markdown) { Owner = this };
                notes.Show();
                return notes;
            case "popout":
                TogglePopOut();
                return _popOut;
            case var q when q.StartsWith("quickstart", StringComparison.Ordinal):
                var guide = new QuickStartWindow(this) { Owner = this };
                guide.Show();
                guide.Demo(q.Length > 11 ? q[11..] : "name");
                return guide;
            default:
                return null;
        }
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>For CI screenshots: fakes a receiver state so every screen can be checked without an iPad.</summary>
    private string? _demo;

    public void ApplyDemo(string state)
    {
        _demo = state;
        _link = state switch
        {
            "mirroring" => new LinkInfo(LinkKind.Ethernet, 1000),
            "waiting" => new LinkInfo(LinkKind.WiFi, 286, 2.437, 62),
            _ => new LinkInfo(LinkKind.WiFi, 1201, 5.5, 88),
        };
        UpdateConnectionUi();
        if (state == "log")
        {
            Log("> uxplay.exe -n PadCast -nh -s 1920x1080@60 -fps 60 -vsync no");
            AddLogLine("12:00:01  Initialized server socket(s)");
            AddLogLine("12:00:04  connection request from Demo's iPad (iPad15,5)");
            AddLogLine("12:00:05  ! lost connection with client");
            SetLogVisible(true);
            return;
        }
        if (state.StartsWith("update-", StringComparison.Ordinal))
        {
            var demoVersion = new Version(_version.Major, _version.Minor + 1, 0);
            var demoName = AppUpdate.PackageName(demoVersion);
            var demoZip = $"https://github.com/{AppUpdate.Repo}/releases/download/v{demoVersion.ToString(3)}/{demoName}";
            ShowUpdateBanner(new ReleaseInfo(demoVersion, "v" + demoVersion.ToString(3), AppUpdate.ReleasesPage, "",
                new UpdatePackage(demoName, demoZip, 143_003_683, demoZip + ".sha256")));
            if (state == "update-downloading")
            {
                SetUpdateUi(UpdateUi.Working);
                ShowUpdateProgress(new(UpdateStep.Downloading, 61_400_000, 143_003_683));
            }
            else if (state == "update-failed")
            {
                SetUpdateUi(UpdateUi.Failed, hint: "The download stopped. Check your internet connection and try again.");
            }
            return;
        }
        if (state == "clash")
        {
            _status.OnProcessStarted();
            _status.ProcessLine("Initialized server socket(s) created");
            ShowNameClash("PadCast");
            return;
        }
        if (state == "devices")
        {
            DeviceAccess.Allow(_settings, new KnownDevice { Id = "4A:1F:9C:20:B3:7E", Name = "Max's iPad", Model = "iPad15,5" });
            DeviceAccess.Allow(_settings, new KnownDevice { Id = "6C:E8:5B:11:02:D4", Name = "Max's iPhone", Model = "iPhone16,2" });
            DeviceAccess.Block(_settings, new KnownDevice { Id = "02:9E:44:A7:C0:15", Name = "Living room iPad", Model = "iPad13,18" });
            return;
        }
        _activeSettings = _settings.Clone();
        _activeSettings.ShowStreamStats = true;
        _status.OnProcessStarted();
        _status.ProcessLine("Initialized server socket(s) created");
        if (state == "waiting") return;
        if (state == "request")
        {
            _status.ProcessLine("connection request from Lena's iPad (iPad14,10) with deviceID = 9A:3C:41:E2:7B:05");
            _status.ProcessLine("client connections have been restricted to those with listed deviceID,");
            return;
        }
        var maxsIpad = new KnownDevice { Id = "4A:1F:9C:20:B3:7E", Name = "Max's iPad", Model = "iPad15,5" };
        DeviceAccess.Allow(_settings, maxsIpad);
        if (_activeSettings != null) DeviceAccess.Allow(_activeSettings, maxsIpad);
        _status.ProcessLine("connection request from Max's iPad (iPad15,5) with deviceID = 4A:1F:9C:20:B3:7E");
        if (state == "music")
        {
            _nowPlaying = new NowPlaying("Weightless", "Marconi Union", "Ambient Transmissions");
            UpdateNowPlayingUi();
            return;
        }
        _status.ProcessLine("*** codec is h265: geometry is (w,h)=(2732,2048) (source); (x,y)=(0,0); (w,h)=(2732,2048)");
        _stats.ProcessLine("<plist version=\"1.0\"><dict><key>FPS</key><real>60</real></dict></plist>");
        _mirroringSince = DateTime.Now.AddMinutes(-12).AddSeconds(-34);
        _recording.ProcessLine(@"Started recording to: C:\Users\Max\Videos\PadCast\PadCast_2026-12-15_18-20-04.1.H265.AAC.mp4",
            DateTime.Now.AddMinutes(-12).AddSeconds(-30));
        RecordingText.Text = "12:30   1.4 GB";
        RecordCheck.IsChecked = true;
        UpdateRecordHint();
        // Stand in for the iPad's picture.
        StageGrid.Children.Add(new Border
        {
            Background = new LinearGradientBrush(Color.FromRgb(0x1D, 0x3B, 0x8F), Color.FromRgb(0x6A, 0x2C, 0x9E), 35),
            Margin = new Thickness(0),
        });
        Placeholder.Visibility = Visibility.Collapsed;
        UpdateStatsText();
    }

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
        UpdatePopOutUi();
    }

    // ================= Status UI =================

    /// <summary>"Max's iPad", or the model name when the device didn't send a name.</summary>
    private string ClientLabel => DeviceModels.Describe(_status.ClientName, _status.ClientModel);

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
            _mirroringSince = state == ReceiverState.Mirroring ? DateTime.Now : null;
            _lastState = state;
            if (!isConnected && wasConnected && !_nowPlaying.IsEmpty)
            {
                ClearNowPlaying(); // calls back into UpdateStatusUi
                return;
            }
            UpdateStatsText();
        }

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

        var recording = _recording.CurrentFile != null ? ", recording" : "";
        (StatusText.Text, StatusDetail.Text) = state switch
        {
            ReceiverState.Stopped => ("Receiver is off", "Start it to connect your iPad."),
            ReceiverState.Starting => ("Starting…", "Getting the receiver ready."),
            ReceiverState.Waiting => ("Waiting for your iPad", $"Visible as {name}"),
            ReceiverState.Connected when music => (ClientLabel, "Playing music"),
            ReceiverState.Connected => ("Connecting…", ClientLabel),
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

    // ================= Log =================

    private void Log(string text) => AddLogLine($"{DateTime.Now:HH:mm:ss}  {text}");

    private void FlushLog()
    {
        if (_pendingLines.IsEmpty) return;
        var stamp = DateTime.Now.ToString("HH:mm:ss");
        while (_pendingLines.TryDequeue(out var line))
        {
            if (line.Length == 0) continue;
            if (_activeSettings?.ShowStreamStats == true && _stats.ProcessLine(line)) continue;
            _recording.ProcessLine(line, DateTime.Now);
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

    private void CopyDiagnostics_Click(object sender, RoutedEventArgs e) => _ = CopyDiagnosticsAsync();

    /// <summary>Puts a bug-report summary on the clipboard. Returns false if the clipboard was busy.</summary>
    private async Task<bool> CopyDiagnosticsAsync()
    {
        var text = await DiagnosticsReport.BuildAsync(_settings, _version,
            UxPlayLocator.Find(_settings.UxPlayPath.Trim(), AppContext.BaseDirectory),
            _status.State.ToString(), _link, LogList.Items.Cast<string>().ToList(), _status.ClientName);
        try
        {
            Clipboard.SetText(text);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            ShowToast("Couldn't copy. Another app is using the clipboard, try again.", success: false);
            return false;
        }
        ShowToast("Diagnostics copied. PIN, device IDs, names and addresses are left out.", success: true);
        return true;
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e) => LogList.Items.Clear();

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

    private void OpenRecordings_Click(object sender, RoutedEventArgs e)
    {
        var folder = _settings.RecordingFolder.Trim();
        if (folder.Length == 0) return;
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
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
            VideoToolbar.Visibility = Visibility.Collapsed;
            ShowLogRows(false);
            WindowState = WindowState.Normal; // needed so a borderless maximize covers the taskbar
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            WindowState = _savedState;
            SidebarColumn.Width = new GridLength(304);
            Sidebar.Visibility = Visibility.Visible;
            VideoToolbar.Visibility = Visibility.Visible;
            ShowLogRows(_logVisible);
        }
        _hotkeys.Refresh();
    }

    private void SetLogVisible(bool visible)
    {
        _logVisible = visible;
        _settings.ShowLog = visible;
        if (visible) LogToggleButton.SetResourceReference(ForegroundProperty, "AccentText");
        else LogToggleButton.ClearValue(ForegroundProperty);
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
        // Fallback for shortcuts Windows didn't let us register (taken by another app, or F12).
        if (_hotkeys.HandleKeyDown(e)) e.Handled = true;
    }
}
