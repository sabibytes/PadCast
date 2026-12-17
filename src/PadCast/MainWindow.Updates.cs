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
}
