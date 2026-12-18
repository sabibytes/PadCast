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

        ReceiverFailedCard.Visibility = Visibility.Collapsed;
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
        ShowReceiverFailed(exitCode.Value);
    }

    /// <summary>
    /// The first time a given uxplay.exe is started, offer to add the firewall rule.
    /// Without it, Windows blocks the iPad's connection (or shows its own confusing prompt).
    /// </summary>
    private void OfferFirewallRuleOnce(string exe)
    {
        if (AppPackage.IsPackaged) return; // the Store package brings its own rule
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
}
