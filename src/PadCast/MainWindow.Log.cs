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
