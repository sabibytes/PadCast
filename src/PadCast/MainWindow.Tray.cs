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
    // ================= Tray =================

    /// <summary>Creates, updates or removes the tray icon to match the settings and the receiver state.</summary>
    private void UpdateTray()
    {
        if (App.ScreenshotMode) return;
        if (!_settings.TrayIcon)
        {
            _tray?.Dispose();
            _tray = null;
            return;
        }
        if (_tray == null)
        {
            _tray = new TrayIcon { MenuFactory = BuildTrayMenu };
            _tray.ShowRequested += ShowFromTray;
        }
        var state = _status.State;
        var recording = _recording.CurrentFile != null;
        var tip = state switch
        {
            ReceiverState.Stopped => "PadCast: receiver is off",
            ReceiverState.Starting => "PadCast: starting",
            ReceiverState.Waiting => "PadCast: waiting for your iPad",
            ReceiverState.Connected => $"PadCast: {ClientLabel} is connecting",
            _ => $"PadCast: mirroring {ClientLabel}" + (recording ? ", recording" : ""),
        };
        Color? dot = state switch
        {
            ReceiverState.Stopped => null,
            _ when recording => Color.FromRgb(0xFF, 0x5C, 0x6C),
            ReceiverState.Mirroring => Color.FromRgb(0x3D, 0xDC, 0x97),
            ReceiverState.Waiting => Color.FromRgb(0x63, 0x66, 0xFF),
            _ => Color.FromRgb(0xF5, 0xB8, 0x3D),
        };
        _tray.SetState(tip, dot);
    }

    private ContextMenu BuildTrayMenu()
    {
        var running = _runner.IsRunning;
        var menu = new ContextMenu();
        menu.Items.Add(TrayItem(running ? "Stop receiver" : "Start receiver", running ? "\uE71A" : "\uE768",
            ToggleReceiver, KeyName(HotkeyAction.StartStop)));
        menu.Items.Add(TrayItem(_popOut != null ? "Put video back" : "Pop out video", "\uE8A7",
            TogglePopOut, KeyName(HotkeyAction.PopOut)));
        var shot = TrayItem("Take screenshot", "\uE722", TakeScreenshot, KeyName(HotkeyAction.Screenshot));
        shot.IsEnabled = _status.State == ReceiverState.Mirroring;
        menu.Items.Add(shot);
        if (_settings.AudioEnabled)
            menu.Items.Add(TrayItem(_settings.Muted ? "Unmute" : "Mute", _settings.Muted ? "\uE767" : "\uE74F",
                ToggleMute, KeyName(HotkeyAction.Mute)));
        menu.Items.Add(new Separator());
        menu.Items.Add(TrayItem("Show PadCast", "\uE737", ShowFromTray));
        menu.Items.Add(TrayItem("Recordings", "\uE714", () =>
        {
            ShowFromTray();
            if (OpenDialog() is { } open) open.Activate(); else OpenRecordings();
        }));
        menu.Items.Add(TrayItem("Settings", "\uE713", () =>
        {
            ShowFromTray();
            if (OpenDialog() is { } open) open.Activate(); else OpenSettings("General");
        }));
        menu.Items.Add(new Separator());
        menu.Items.Add(TrayItem("Quit PadCast", "\uE7E8", Quit));
        return menu;
    }

    private MenuItem TrayItem(string header, string glyph, Action action, string keys = "")
    {
        var item = new MenuItem
        {
            Header = header,
            InputGestureText = keys,
            Icon = new TextBlock { Text = glyph, Style = (Style)FindResource("Icon"), FontSize = 13 },
        };
        item.Click += (_, _) => action();
        return item;
    }

    private void HideToTray()
    {
        Hide();
        if (_toldAboutTray) return;
        _toldAboutTray = true;
        _tray?.ShowMessage("PadCast is still running",
            _runner.IsRunning ? "Your iPad can still connect. Quit from this icon's menu."
                              : "Open it again or quit from this icon's menu.");
    }

    private void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = _maximized ? WindowState.Maximized : WindowState.Normal;
        Activate();
    }

    private void Quit()
    {
        _quitting = true;
        // A dialog still open would keep its ShowDialog loop running under a closed window.
        foreach (var w in OwnedWindows.OfType<Window>().ToList()) w.Close();
        Close();
    }

    private Window? OpenDialog() => OwnedWindows.OfType<SettingsWindow>().FirstOrDefault();
}
