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
    /// <summary>For CI screenshots: opens one of the other windows without blocking.</summary>
    public Window? OpenForScreenshot(string page)
    {
        var settingsPage = page.StartsWith("settings:", StringComparison.Ordinal) ? page[9..] : "General";
        if (page.StartsWith("settings", StringComparison.Ordinal)) page = "settings";
        switch (page)
        {
            case "settings":
                if (_demo == "store") AppPackage.Simulated = true;
                var settings = new SettingsWindow(_settings, _version, Capitalize(settingsPage)) { Owner = this };
                settings.Show();
                if (_demo != "store") settings.ShowUpdateResult(_demo == "update"
                    ? new(UpdateOutcome.Available, "PadCast 0.7.0 is available.", AppUpdate.ReleasesPage, CanInstall: true)
                    : new(UpdateOutcome.UpToDate, $"You're up to date ({_version.ToString(3)})."));
                settings.Dispatcher.BeginInvoke(() => settings.CheckNowButton.BringIntoView(), DispatcherPriority.Loaded);
                return settings;
            case "whatsnew" when WhatsNew.LoadLatest() is { } latest:
                var notes = new WhatsNewWindow(latest.Version, latest.Markdown) { Owner = this };
                notes.Show();
                return notes;
            case "crash":
            case "crash-before":
                Exception sample;
                try { throw new InvalidOperationException("Demo crash for the screenshot", new System.IO.IOException("The file is in use.")); }
                catch (Exception ex) { sample = ex; }
                var crash = new CrashWindow(CrashLog.Build(sample, _settings, LogList.Items.Cast<string>().ToList(), null),
                    happenedBefore: page == "crash-before");
                crash.Show();
                return crash;
            case "recordings":
            case "recordings-empty":
                var list = new RecordingsWindow(_settings.RecordingFolder, () => null) { Owner = this };
                list.ShowDemo(empty: page == "recordings-empty");
                list.Show();
                return list;
            case "draw":
                StartDrawing(StageGrid);
                _draw!.Dispatcher.BeginInvoke(() => _draw?.Demo(), DispatcherPriority.Loaded);
                return _draw;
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
        if (state == "support")
        {
            _settings.MirrorSessions = SupportPrompt.SessionsBeforeAsking;
            ShowSupportCard();
            return;
        }
        if (state == "receiver-failed")
        {
            Log("! UxPlay stopped unexpectedly (exit code -1073741819).");
            ShowReceiverFailed(-1073741819);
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
}
