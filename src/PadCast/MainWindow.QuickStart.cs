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
}
