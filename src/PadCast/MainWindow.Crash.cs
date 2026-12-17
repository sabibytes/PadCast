using System.Windows;
using PadCast.Core;
using PadCast.Services;

namespace PadCast;

public partial class MainWindow
{
    // ================= Crashes =================

    /// <summary>What a crash report may include: settings (to remove names and IDs), recent log lines, the device.</summary>
    internal (ReceiverSettings, IReadOnlyList<string>, string?) CrashContext() =>
        (_settings, LogList.Items.Cast<string>().ToList(), _status.ClientName);

    /// <summary>Closes for real (not to the tray) and stops the receiver. Used after a crash.</summary>
    internal void QuitNow() => Quit();

    private int? _failedExitCode;

    private void ShowReceiverFailed(int exitCode)
    {
        _failedExitCode = exitCode;
        ReceiverFailedText.Text = "PadCast restarted it a few times, but it stopped again each time. " +
            "Reporting it sends the details on GitHub, so it can be fixed.";
        ReceiverFailedCard.Visibility = Visibility.Visible;
        if (!IsActive || !IsVisible)
            _tray?.ShowMessage("The receiver keeps stopping", "Click to see what you can do.", ShowFromTray);
    }

    private async void ReceiverFailedReport_Click(object sender, RoutedEventArgs e)
    {
        var diagnostics = await DiagnosticsReport.BuildAsync(_settings, _version, FindUxPlay(),
            _status.State.ToString(), _link, LogList.Items.Cast<string>().ToList(), _status.ClientName);
        var body = CrashReport.Body($"Diagnostics (UxPlay exit code {_failedExitCode})", diagnostics);
        try { Clipboard.SetText(body); }
        catch (System.Runtime.InteropServices.ExternalException) { /* the link has what fits */ }
        WhatsNew.OpenUrl(CrashReport.IssueUrl("The receiver keeps stopping", body));
    }

    private void ReceiverFailedRetry_Click(object sender, RoutedEventArgs e)
    {
        ReceiverFailedCard.Visibility = Visibility.Collapsed;
        _restartPolicy.Reset();
        if (!_runner.IsRunning) StartReceiver();
    }

    private void ReceiverFailedClose_Click(object sender, RoutedEventArgs e) =>
        ReceiverFailedCard.Visibility = Visibility.Collapsed;
}
