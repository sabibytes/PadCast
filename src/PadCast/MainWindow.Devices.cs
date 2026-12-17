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
    // ================= Who can connect =================

    private void OnDeviceRefused(KnownDevice device)
    {
        var name = device.Name.Length > 0 ? device.Name : "A device";
        if (device.Id.Length == 0)
        {
            Log($"! {name} tried to connect without a device ID and was refused.");
            return;
        }
        Log($"{name} ({DeviceModels.Name(device.Model) ?? device.Model}, {device.Id}) tried to connect. It isn't allowed yet.");
        if (_notNow.Contains(device.Id) || _askingAbout?.Id == device.Id) return;
        _askingAbout = device;
        DevicePromptTitle.Text = $"{name} wants to connect";
        var model = DeviceModels.Name(device.Model);
        DevicePromptText.Text = (model != null && model != device.Name ? model + ". " : "") +
                                "Only allow it if you know this device. Anyone on your network can try to connect.";
        DevicePrompt.ToolTip = $"{device.Model} {device.Id}".Trim();
        DevicePromptButtons.Visibility = Visibility.Visible;
        DevicePrompt.Visibility = Visibility.Visible;
        PendingDeviceChanged?.Invoke();
        if ((IsActive && IsVisible) || OwnedWindows.OfType<QuickStartWindow>().Any(w => w.IsActive)) return;
        // Not looking at PadCast: a Windows notification (from the tray icon) and a flashing taskbar button.
        // Allowing happens in PadCast itself, where you see which device it is.
        _tray?.ShowMessage($"{name} wants to connect",
            (model ?? "A device") + " is asking to mirror to this PC. Click to allow or block it.", ShowFromTray);
        if (IsVisible) Native.Flash(new WindowInteropHelper(this).Handle);
    }

    private void DeviceAllow_Click(object sender, RoutedEventArgs e) => AllowPendingDevice();

    public void AllowPendingDevice()
    {
        if (_askingAbout is not { } d) return;
        DeviceAccess.Allow(_settings, d);
        TrySaveSettings();
        Log($"Allowed {d.Name} ({d.Id}).");
        _askingAbout = null;
        // PadCast's UxPlay reads the list on every request. Another build only reads it at start.
        if (_runner.IsRunning && !_status.LiveControls)
        {
            StopReceiver();
            StartReceiver();
        }
        DevicePromptTitle.Text = $"{d.Name} is allowed";
        DevicePromptText.Text = "Choose PadCast in Screen Mirroring on the iPad again.";
        DevicePromptButtons.Visibility = Visibility.Collapsed;
        PendingDeviceChanged?.Invoke();
    }

    private void DeviceBlock_Click(object sender, RoutedEventArgs e) => BlockPendingDevice();

    public void BlockPendingDevice()
    {
        if (_askingAbout is not { } d) return;
        DeviceAccess.Block(_settings, d);
        TrySaveSettings();
        Log($"Blocked {d.Name} ({d.Id}). Unblock it in Settings > Connection.");
        _askingAbout = null;
        DevicePrompt.Visibility = Visibility.Collapsed;
        CheckRestartNeeded();
        PendingDeviceChanged?.Invoke();
    }

    private void DeviceLater_Click(object sender, RoutedEventArgs e)
    {
        if (_askingAbout is { } d) _notNow.Add(d.Id);
        _askingAbout = null;
        DevicePrompt.Visibility = Visibility.Collapsed;
    }
}
