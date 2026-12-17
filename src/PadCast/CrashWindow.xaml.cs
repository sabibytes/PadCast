using System.Windows;
using System.Windows.Interop;
using PadCast.Core;
using PadCast.Interop;
using PadCast.Services;

namespace PadCast;

/// <summary>
/// Shown when PadCast crashed (now, or the last time it ran). Offers a pre-filled GitHub issue;
/// nothing is sent unless the user submits it in the browser.
/// </summary>
public partial class CrashWindow : Window
{
    private readonly string _title;
    private readonly string _report;

    /// <summary>What the user chose: restart PadCast after closing this window.</summary>
    public bool RestartRequested { get; private set; }

    /// <param name="happenedBefore">True when PadCast closed unexpectedly the last time it ran.</param>
    public CrashWindow(string details, bool happenedBefore)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => Native.UseDarkTitleBar(new WindowInteropHelper(this).Handle);
        _title = $"PadCast {App.Version.ToString(3)} crashed";
        _report = details;
        DetailsBox.Text = details;
        if (happenedBefore)
        {
            TitleText.Text = "PadCast closed unexpectedly last time";
            LeadText.Text = "Sorry about that. If you report it, it can be fixed in the next version.";
            CloseButton.Content = "Not now";
            RestartButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            TitleText.Text = "PadCast ran into a problem and has to close";
            LeadText.Text = "Your settings are saved. Reporting it helps fix it in the next version.";
            CloseButton.Content = "Close";
        }
    }

    private void Report_Click(object sender, RoutedEventArgs e)
    {
        var body = CrashReport.Body("What went wrong", _report);
        // A long report doesn't fit in a link; the issue text then says to paste the rest.
        TryCopy(body);
        WhatsNew.OpenUrl(CrashReport.IssueUrl(_title, body));
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (!TryCopy(_report)) return;
        CopyIcon.Text = "\uE73E";
        CopyLabel.Text = "Copied";
    }

    private static bool TryCopy(string text)
    {
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            return false;
        }
    }

    private void Restart_Click(object sender, RoutedEventArgs e)
    {
        RestartRequested = true;
        Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
