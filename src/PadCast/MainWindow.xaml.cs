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
    /// <summary>The device being recorded, for the file name.</summary>
    private string? _recordingDevice;
    private RecordingsWindow? _recordingsWindow;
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
            [DrawBadge] = "1.1.0:draw",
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
        // It comes from the PC, not the person: 0.5.1 to 1.0 used the Windows account's first name, which
        // everyone on the network could see. That automatic name is swapped once; typed names stay.
        if (!_settings.NeutralNameChecked && !App.ScreenshotMode)
        {
            var name = _settings.DeviceName.Trim();
            var replace = (!_settings.UniqueNameChecked && name == ReceiverName.OldDefault)
                          || ReceiverName.IsOldPersonalName(name, Native.UserDisplayName(), Environment.UserName);
            _settings.UniqueNameChecked = true;
            _settings.NeutralNameChecked = true;
            if (replace)
            {
                string? host = null;
                try { host = System.Net.Dns.GetHostName(); } catch (System.Net.Sockets.SocketException) { }
                _settings.DeviceName = ReceiverName.Suggest(host ?? Environment.MachineName);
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
        _recording.Changed += () =>
        {
            if (_recording.CurrentFile != null) _recordingDevice = ClientLabel;
            UpdateRecordingUi();
            UpdateStatusUi();
            _recordingsWindow?.Refresh();
        };

        _runner.OutputLine += line => _pendingLines.Enqueue(line);
        _runner.Exited += code => Dispatcher.BeginInvoke(() => OnReceiverExited(code));
        _status.Changed += UpdateStatusUi;
        _status.NameClash += name => Dispatcher.BeginInvoke(() => ShowNameClash(name));
        _status.VideoSizeChanged += () => Dispatcher.BeginInvoke(FitToVideo, DispatcherPriority.Background);
        // Predict UxPlay's decision with the settings the receiver was started with.
        // Predicts UxPlay's answer: the live list with PadCast's UxPlay, the start-up list otherwise.
        _status.Admits = id => DeviceAccess.Admits(_status.LiveControls ? _settings : _activeSettings ?? _settings, id);
        _status.DeviceRefused += OnDeviceRefused;

        if (!App.ScreenshotMode) RestorePlacement();
        StateChanged += (_, _) =>
        {
            if (WindowState != WindowState.Minimized && !_cleanView) _maximized = WindowState == WindowState.Maximized;
        };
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
        _hotkeys.Bind(HotkeyAction.Draw, ToggleDrawing);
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
            if (!App.ScreenshotMode)
            {
                RememberPlacement();
                TrySaveSettings();
                SingleInstance.Release();
            }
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
            Log($"This PC now shows up as \"{_renamedTo}\" on iPads. Change it in Settings > Connection.");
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
            else if (CrashLog.TakePending() is { } crash && !App.Autostarted)
                new CrashWindow(crash, happenedBefore: true) { Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner }.ShowDialog();
            if (_settings.StartReceiverOnLaunch && !_runner.IsRunning && FindUxPlay() != null) StartReceiver();
            if (_settings.CheckForUpdates && !AppPackage.IsPackaged && AppUpdate.IsCheckDue(_settings.LastUpdateCheckUtc, DateTime.UtcNow))
                await CheckForUpdatesAsync(manual: false);
        });
    }
}
