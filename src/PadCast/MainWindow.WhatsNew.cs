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
}
