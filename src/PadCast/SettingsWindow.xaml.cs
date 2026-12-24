using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Win32;
using PadCast.Core;
using PadCast.Interop;
using PadCast.Services;

namespace PadCast;

/// <summary>All configuration. Works on a copy; nothing changes unless the user presses Save.</summary>
public partial class SettingsWindow : Window
{
    public ReceiverSettings Result { get; }

    private readonly Dictionary<HotkeyAction, string> _bindings = new();
    private readonly Dictionary<HotkeyAction, Button> _keyButtons = new();
    private HotkeyAction? _capturing;

    /// <summary>Runs an update check from the "Check now" button; returns a message to show.</summary>
    public Func<Task<UpdateCheckResult>>? CheckForUpdatesNow { get; set; }
    /// <summary>Starts the update in the main window, which shows its progress. Settings saves and closes first.</summary>
    public Action? InstallUpdateNow { get; set; }
    private string? _releaseUrl;
    public Action? ShowWhatsNew { get; set; }
    /// <summary>Opens the quick start guide once Settings has saved and closed.</summary>
    public Action? ShowQuickStart { get; set; }
    public Action<string>? Log { get; set; }

    public SettingsWindow(ReceiverSettings settings, Version version, string page = "General")
    {
        InitializeComponent();
        Result = settings.Clone();
        SourceInitialized += (_, _) => Native.UseDarkTitleBar(new WindowInteropHelper(this).Handle);

        var s = Result;
        AutostartCheck.IsChecked = s.StartWithWindows;
        if (AppPackage.IsPackaged) ShowStoreVersion();
        StartReceiverCheck.IsChecked = s.StartReceiverOnLaunch;
        UpdatesCheck.IsChecked = s.CheckForUpdates;
        TrayCheck.IsChecked = s.TrayIcon;
        CloseToTrayCheck.IsChecked = s.CloseToTray;
        Tray_Click(null, null);
        VersionLine.Text = $"You have PadCast {version.ToString(3)}" + (AppPackage.IsPackaged ? " from the Microsoft Store" : "");
        AboutVersion.Text = $"Version {version.ToString(3)}";

        DeviceNameBox.Text = s.DeviceName;
        HideHostCheck.IsChecked = s.HideHostName;
        PinBox.Text = s.Pin;
        FixedPortsCheck.IsChecked = s.FixedPorts;
        AskDevicesCheck.IsChecked = s.AskBeforeNewDevices;
        UpdateAskHint();
        RefreshDevices();
        DeviceNameBox.TextChanged += (_, _) => UpdateHostHint();
        UpdateHostHint();

        QualityCombo.SelectedIndex = (int)s.Quality;
        CustomWidthBox.Text = s.CustomWidth.ToString();
        CustomHeightBox.Text = s.CustomHeight.ToString();
        CustomFpsBox.Text = s.CustomFps.ToString();
        CustomHevcCheck.IsChecked = s.CustomHevc;
        RotateCombo.SelectedIndex = (int)s.Rotation;
        FlipCombo.SelectedIndex = (int)s.Flip;
        EmbedCheck.IsChecked = s.EmbedVideo;
        FitWindowCheck.IsChecked = s.FitWindowToVideo;
        KeepAwakeCheck.IsChecked = s.KeepAwake;
        StatsCheck.IsChecked = s.ShowStreamStats;
        AirPlayVideoCheck.IsChecked = s.AirPlayVideo;
        SinkCombo.SelectedIndex = (int)s.VideoSink;

        AudioCheck.IsChecked = s.AudioEnabled;
        LowLatencyCheck.IsChecked = s.LowLatency;
        MusicCheck.IsChecked = s.MusicMode;
        ConnectSoundCheck.IsChecked = s.ConnectSound;

        RecordCheck.IsChecked = s.RecordToMp4;
        RecordFolderBox.Text = s.RecordingFolder;
        ObsCheck.IsChecked = s.ObsRtpOutput;
        ObsPortBox.Text = s.ObsRtpPort.ToString();

        GlobalKeysCheck.IsChecked = s.GlobalHotkeys;
        foreach (var action in Enum.GetValues<HotkeyAction>())
            _bindings[action] = HotkeyDefaults.Resolve(s.KeyBindings, action)?.ToString() ?? "";
        BuildKeyRows();

        UxPlayPathBox.Text = s.UxPlayPath;
        ExtraArgsBox.Text = s.ExtraArguments;
        UpdateUxPlayFound();

        UpdateQualityUi();
        NavList.SelectedItem = NavList.Items.Cast<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == page)
                               ?? NavList.Items[0];
    }

    // ================= Navigation =================

    private void Nav_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (NavList.SelectedItem is not ListBoxItem item) return;
        foreach (var page in new FrameworkElement[]
                 { PageGeneral, PageConnection, PageVideo, PageAudio, PageRecording, PageShortcuts, PageAdvanced, PageAbout })
            page.Visibility = page.Name == "Page" + item.Tag ? Visibility.Visible : Visibility.Collapsed;
        PageScroll.ScrollToTop();
        if (_capturing != null) EndCapture();
    }

    // ================= Small helpers =================

    public static string QualityDescription(QualityPreset preset) => preset switch
    {
        QualityPreset.Standard => "1080p, H.264, 60 fps. Works on any Wi-Fi.",
        QualityPreset.High => "1440p, HEVC, 60 fps. Best on 5 GHz Wi-Fi or Ethernet.",
        QualityPreset.Native => "The iPad's full 2732 × 2048, HEVC. Use Ethernet for a steady picture.",
        _ => "Your own size and frame rate.",
    };

    private void Quality_Changed(object sender, SelectionChangedEventArgs e) => UpdateQualityUi();

    private void UpdateQualityUi()
    {
        if (CustomPanel == null) return;
        var preset = (QualityPreset)Math.Max(0, QualityCombo.SelectedIndex);
        CustomPanel.Visibility = preset == QualityPreset.Custom ? Visibility.Visible : Visibility.Collapsed;
        QualityHint.Text = QualityDescription(preset);
    }

    private void UpdateHostHint()
    {
        var name = DeviceNameBox.Text.Trim().Length > 0 ? DeviceNameBox.Text.Trim() : "PadCast";
        HideHostHint.Text = $"Shows “{name}” instead of “{name}@{Environment.MachineName}”.";
    }

    private string? FindUxPlay() => UxPlayLocator.Find(UxPlayPathBox.Text.Trim(), AppContext.BaseDirectory);

    private void UxPlayPath_Changed(object sender, TextChangedEventArgs e) => UpdateUxPlayFound();

    private void UpdateUxPlayFound()
    {
        if (UxPlayFoundText == null) return;
        var found = FindUxPlay();
        UxPlayFoundText.Text = found == null
            ? "Not found. Download the full release, or choose uxplay.exe."
            : UxPlayEnvironment.IsBundled(found, AppContext.BaseDirectory)
                ? "Leave empty to use the UxPlay that comes with PadCast."
                : "Using " + found;
    }

    private static int ParseInt(string text, int fallback) => int.TryParse(text.Trim(), out var v) ? v : fallback;

    // ================= Shortcuts =================

    private void BuildKeyRows()
    {
        var row = 0;
        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            KeyGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock
            {
                Text = HotkeyDefaults.Describe(action), VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 4, 12, 4), FontSize = 13,
            };
            var button = new Button
            {
                Style = (Style)FindResource("KeyButton"), Margin = new Thickness(0, 4, 4, 4),
                ToolTip = "Click, then press the new keys",
            };
            AutomationPropertiesHelper(button, HotkeyDefaults.Describe(action));
            button.Click += (_, _) => StartCapture(action);
            button.LostKeyboardFocus += (_, _) => { if (_capturing == action) EndCapture(); };
            var reset = new Button
            {
                Style = (Style)FindResource("GhostButton"), Padding = new Thickness(8, 6, 8, 6),
                ToolTip = "Back to " + Hotkey.Parse(HotkeyDefaults.Bindings[action])!.Value.ToDisplayString(),
                Content = new TextBlock { Style = (Style)FindResource("Icon"), Text = "", FontSize = 12 },
            };
            reset.Click += (_, _) => SetBinding(action, HotkeyDefaults.Bindings[action]);
            Grid.SetRow(label, row);
            Grid.SetRow(button, row);
            Grid.SetColumn(button, 1);
            Grid.SetRow(reset, row);
            Grid.SetColumn(reset, 2);
            KeyGrid.Children.Add(label);
            KeyGrid.Children.Add(button);
            KeyGrid.Children.Add(reset);
            _keyButtons[action] = button;
            row++;
        }
        RefreshKeyButtons();
    }

    private static void AutomationPropertiesHelper(DependencyObject element, string name) =>
        System.Windows.Automation.AutomationProperties.SetName(element, name);

    private void RefreshKeyButtons()
    {
        foreach (var (action, button) in _keyButtons)
        {
            if (_capturing == action) continue;
            var hk = Hotkey.Parse(_bindings[action]);
            button.Content = hk?.ToDisplayString() ?? "Not set";
            button.Foreground = (System.Windows.Media.Brush)FindResource(hk == null ? "Faint" : "Text");
            button.ClearValue(BorderBrushProperty);
        }
    }

    private void StartCapture(HotkeyAction action)
    {
        if (_capturing != null) EndCapture();
        _capturing = action;
        var button = _keyButtons[action];
        button.Content = "Press keys…";
        button.Foreground = (System.Windows.Media.Brush)FindResource("AccentText");
        button.BorderBrush = (System.Windows.Media.Brush)FindResource("Accent");
        button.Focus();
    }

    private void EndCapture()
    {
        _capturing = null;
        RefreshKeyButtons();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (_capturing is not { } action)
        {
            base.OnPreviewKeyDown(e);
            return;
        }
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = HotkeyManager.CurrentModifiers();

        if (key == Key.Escape && mods == HotkeyModifiers.None)
        {
            EndCapture();
            return;
        }
        if ((key == Key.Back || key == Key.Delete) && mods == HotkeyModifiers.None)
        {
            SetBinding(action, "");
            EndCapture();
            return;
        }
        if (HotkeyManager.FromKeyEvent(e) is not { } hk)
        {
            _keyButtons[action].Content = new Hotkey(mods, "…").ToDisplayString();
            return;
        }
        if (hk.Key is "Tab" or "Escape" && mods is HotkeyModifiers.None or HotkeyModifiers.Shift)
        {
            ShowNote($"{hk.ToDisplayString()} can't be a shortcut on its own. Add Ctrl or Alt.");
            return;
        }
        SetBinding(action, hk.ToString());
        EndCapture();
    }

    private void SetBinding(HotkeyAction action, string value)
    {
        var note = "";
        if (value.Length > 0)
        {
            var display = Hotkey.Parse(value)!.Value.ToDisplayString();
            foreach (var other in _bindings.Keys.ToList())
            {
                if (other != action && Hotkey.Parse(_bindings[other]) is { } h && h.ToString() == value)
                {
                    _bindings[other] = "";
                    note = $"{display} was used for “{HotkeyDefaults.Describe(other)}”, which now has no shortcut.";
                }
            }
            if (value == "F12")
                note = "Windows reserves F12, so it only works while PadCast is the active window.";
            else if (Hotkey.Parse(value) is { Modifiers: HotkeyModifiers.None or HotkeyModifiers.Shift } plain &&
                     plain.Key.Length == 1 && note.Length == 0)
                note = $"{display} on its own also fires while you type in PadCast. Adding Ctrl or Alt is safer.";
        }
        _bindings[action] = value;
        ShowNote(note);
        RefreshKeyButtons();
    }

    private void ShowNote(string text)
    {
        KeyNote.Text = text;
        KeyNote.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ResetKeys_Click(object sender, RoutedEventArgs e)
    {
        foreach (var action in Enum.GetValues<HotkeyAction>()) _bindings[action] = HotkeyDefaults.Bindings[action];
        ShowNote("");
        RefreshKeyButtons();
    }

    // ================= Buttons =================

    /// <summary>The Store version: Windows starts and updates PadCast, so those rows point there.</summary>
    private void ShowStoreVersion()
    {
        AutostartCheck.Visibility = Visibility.Collapsed;
        StartupSettingsButton.Visibility = Visibility.Visible;
        ShowStartupTaskState();
        Activated += (_, _) => ShowStartupTaskState(); // back from Windows Settings
        UpdatesRow.Visibility = Visibility.Collapsed;
        FirewallRow.Visibility = Visibility.Collapsed; // the package brings its own rule
        CheckNowButton.Content = "Open the Store";
        UpdateResult.Text = "The Microsoft Store keeps PadCast up to date.";
    }

    private void ShowStartupTaskState() =>
        AutostartHint.Text = AppPackage.StartupEnabled()
            ? "On. PadCast opens minimized when you sign in. Switch it off in Startup apps."
            : "Off. Switch on PadCast in Startup apps, and it opens minimized when you sign in.";

    private void StartupSettings_Click(object sender, RoutedEventArgs e) => AppPackage.OpenStartupSettings();

    private async void CheckNow_Click(object sender, RoutedEventArgs e)
    {
        if (AppPackage.IsPackaged)
        {
            AppPackage.OpenStoreUpdates();
            return;
        }
        // After finding a new version, the same button installs it (or opens its download page).
        if (_releaseUrl != null)
        {
            if (InstallUpdateNow != null)
            {
                // Keep what was changed here: save (and close) first, then update.
                Save_Click(sender, e);
                if (DialogResult == true) InstallUpdateNow();
            }
            else WhatsNew.OpenUrl(_releaseUrl);
            return;
        }
        if (CheckForUpdatesNow == null) return;
        CheckNowButton.IsEnabled = false;
        UpdateIcon.Visibility = Visibility.Collapsed;
        UpdateResult.ClearValue(TextBlock.ForegroundProperty);
        UpdateResult.Text = "Checking…";
        var result = await CheckForUpdatesNow();
        CheckNowButton.IsEnabled = true;
        ShowUpdateResult(result);
    }

    public void ShowUpdateResult(UpdateCheckResult result)
    {
        UpdateResult.Text = result.Text;
        var (glyph, brush) = result.Outcome switch
        {
            UpdateOutcome.UpToDate => ("\uE73E", "Good"),
            UpdateOutcome.Available => ("\uE7BA", "Warn"),
            _ => ("\uE783", "Danger"),
        };
        UpdateIcon.Text = glyph;
        UpdateIcon.Foreground = UpdateResult.Foreground = (System.Windows.Media.Brush)FindResource(brush);
        UpdateIcon.Visibility = Visibility.Visible;
        if (result.Outcome == UpdateOutcome.Available && result.Url != null)
        {
            _releaseUrl = result.Url;
            CheckNowButton.Content = result.CanInstall ? "Update now" : "Download";
        }
    }

    private void Firewall_Click(object sender, RoutedEventArgs e)
    {
        var exe = FindUxPlay();
        if (exe == null)
        {
            MessageBox.Show(this, "PadCast can't find uxplay.exe. Check Advanced settings.", "PadCast");
            return;
        }
        var ok = FirewallHelper.AddRule(exe);
        Log?.Invoke(ok ? $"Firewall rule \"{FirewallHelper.RuleName}\" added for private networks."
                       : "! The firewall rule wasn't added (cancelled or failed).");
        FooterHint.Text = ok ? "Firewall rule added. Your network must be set to Private." : "The firewall rule wasn't added.";
    }

    private void BrowseRecording_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Folder for recordings" };
        if (System.IO.Directory.Exists(RecordFolderBox.Text)) dlg.InitialDirectory = RecordFolderBox.Text;
        if (dlg.ShowDialog(this) == true) RecordFolderBox.Text = dlg.FolderName;
    }

    private void BrowseUxPlay_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Find uxplay.exe", Filter = "uxplay.exe|uxplay.exe|Programs|*.exe" };
        if (dlg.ShowDialog(this) == true) UxPlayPathBox.Text = dlg.FileName;
    }

    private void CopyObs_Click(object sender, RoutedEventArgs e)
    {
        var copy = Result.Clone();
        copy.ObsRtpPort = ParseInt(ObsPortBox.Text, copy.ObsRtpPort);
        copy.Quality = (QualityPreset)Math.Max(0, QualityCombo.SelectedIndex);
        copy.CustomHevc = CustomHevcCheck.IsChecked == true;
        Clipboard.SetText(UxPlayArguments.ObsPipeline(copy));
        ObsCopied.Text = "Copied. Paste it into a GStreamer Source in OBS.";
    }

    private void WhatsNew_Click(object sender, RoutedEventArgs e) => ShowWhatsNew?.Invoke();

    private void QuickStart_Click(object sender, RoutedEventArgs e)
    {
        // The guide can rename this PC, so keep what was changed here: save (and close) first.
        Save_Click(sender, e);
        if (DialogResult == true) ShowQuickStart?.Invoke();
    }

    private void GitHub_Click(object sender, RoutedEventArgs e) => WhatsNew.OpenUrl("https://github.com/" + AppUpdate.Repo);

    private void Support_Click(object sender, RoutedEventArgs e) => WhatsNew.OpenUrl(App.SupportUrl);

    // ================= Who can connect =================

    private sealed record DeviceRow(string Id, string Name, string Detail, string Action, string ActionLabel,
        string Glyph, System.Windows.Media.Brush GlyphBrush);

    private void RefreshDevices()
    {
        var s = Result;
        var good = (System.Windows.Media.Brush)FindResource("Good");
        var danger = (System.Windows.Media.Brush)FindResource("Danger");
        var rows = s.AllowedDevices
            .Select(d => new DeviceRow(d.Id, Label(d), Detail(d, "Allowed"), "Remove", $"Remove {Label(d)}", "\uE73E", good))
            .Concat(s.BlockedDevices
                .Select(d => new DeviceRow(d.Id, Label(d), Detail(d, "Blocked"), "Unblock", $"Unblock {Label(d)}", "\uE733", danger)))
            .ToList();
        DeviceList.ItemsSource = rows;
        NoDevicesText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        static string Label(KnownDevice d) => d.Name.Length > 0 ? d.Name : "Unnamed device";
        static string Detail(KnownDevice d, string state) =>
            DeviceModels.Name(d.Model) is { } model ? $"{state}. {model}" : $"{state}. Device ID {d.Id}";
    }

    private void DeviceForget_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id }) DeviceAccess.Forget(Result, id);
        RefreshDevices();
    }

    private void AskDevices_Click(object sender, RoutedEventArgs e) => UpdateAskHint();

    private void UpdateAskHint()
    {
        var on = AskDevicesCheck.IsChecked == true;
        AskDevicesHint.Text = on
            ? "Recommended. New devices only get in after you allow them."
            : "Off: anyone on your network can mirror to this PC. Blocked devices stay blocked.";
        AskDevicesHint.Foreground = (System.Windows.Media.Brush)FindResource(on ? "Muted" : "Warn");
    }

    // Without the icon there is nothing to quit from, so "keep running" needs it.
    private void Tray_Click(object? sender, RoutedEventArgs? e)
    {
        CloseToTrayCheck.IsEnabled = TrayCheck.IsChecked == true;
        if (!CloseToTrayCheck.IsEnabled) CloseToTrayCheck.IsChecked = false;
    }

    public Func<Task<bool>>? CopyDiagnostics { get; set; }

    private async void CopyDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        if (CopyDiagnostics == null) return;
        CopyDiagnosticsButton.IsEnabled = false;
        try
        {
            if (!await CopyDiagnostics()) return;
            CopyDiagnosticsIcon.Text = "\uE73E";
            CopyDiagnosticsLabel.Text = "Copied";
            await Task.Delay(2500);
            CopyDiagnosticsIcon.Text = "\uE8C8";
            CopyDiagnosticsLabel.Text = "Copy diagnostics";
        }
        finally
        {
            CopyDiagnosticsButton.IsEnabled = true;
        }
    }

    private void NewIssue_Click(object sender, RoutedEventArgs e) =>
        WhatsNew.OpenUrl("https://github.com/" + AppUpdate.Repo + "/issues/new");

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var s = Result;
        s.StartWithWindows = AppPackage.IsPackaged ? AppPackage.StartupEnabled() : AutostartCheck.IsChecked == true;
        s.StartReceiverOnLaunch = StartReceiverCheck.IsChecked == true;
        s.CheckForUpdates = UpdatesCheck.IsChecked == true;
        s.TrayIcon = TrayCheck.IsChecked == true;
        s.CloseToTray = s.TrayIcon && CloseToTrayCheck.IsChecked == true;

        s.DeviceName = DeviceNameBox.Text.Trim();
        s.HideHostName = HideHostCheck.IsChecked == true;
        s.Pin = PinBox.Text.Trim();
        s.FixedPorts = FixedPortsCheck.IsChecked == true;
        s.AskBeforeNewDevices = AskDevicesCheck.IsChecked == true;

        s.Quality = (QualityPreset)Math.Max(0, QualityCombo.SelectedIndex);
        s.CustomWidth = ParseInt(CustomWidthBox.Text, s.CustomWidth);
        s.CustomHeight = ParseInt(CustomHeightBox.Text, s.CustomHeight);
        s.CustomFps = ParseInt(CustomFpsBox.Text, s.CustomFps);
        s.CustomHevc = CustomHevcCheck.IsChecked == true;
        s.Rotation = (VideoRotation)Math.Max(0, RotateCombo.SelectedIndex);
        s.Flip = (VideoFlip)Math.Max(0, FlipCombo.SelectedIndex);
        s.EmbedVideo = EmbedCheck.IsChecked == true;
        s.FitWindowToVideo = FitWindowCheck.IsChecked == true;
        s.KeepAwake = KeepAwakeCheck.IsChecked == true;
        s.ShowStreamStats = StatsCheck.IsChecked == true;
        s.AirPlayVideo = AirPlayVideoCheck.IsChecked == true;
        s.VideoSink = (VideoSink)Math.Max(0, SinkCombo.SelectedIndex);

        s.AudioEnabled = AudioCheck.IsChecked == true;
        s.LowLatency = LowLatencyCheck.IsChecked == true;
        s.MusicMode = MusicCheck.IsChecked == true;
        s.ConnectSound = ConnectSoundCheck.IsChecked == true;

        s.RecordToMp4 = RecordCheck.IsChecked == true;
        s.RecordingFolder = RecordFolderBox.Text.Trim();
        s.ObsRtpOutput = ObsCheck.IsChecked == true;
        s.ObsRtpPort = ParseInt(ObsPortBox.Text, s.ObsRtpPort);

        s.GlobalHotkeys = GlobalKeysCheck.IsChecked == true;
        // Store only what differs from the defaults, so future default changes still reach users.
        s.KeyBindings = _bindings
            .Where(kv => kv.Value != HotkeyDefaults.Bindings[kv.Key])
            .ToDictionary(kv => kv.Key.ToString(), kv => kv.Value);

        s.UxPlayPath = UxPlayPathBox.Text.Trim();
        s.ExtraArguments = ExtraArgsBox.Text.Trim();

        var errors = UxPlayArguments.Validate(s);
        if (errors.Count > 0)
        {
            MessageBox.Show(this, string.Join("\n", errors), "Check these settings",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        DialogResult = true;
    }
}
