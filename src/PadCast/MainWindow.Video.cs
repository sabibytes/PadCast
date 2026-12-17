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
    // ================= Embedded video =================

    /// <summary>The host the video should live in: the pop-out window while it's open.</summary>
    private VideoHost ActiveHost => _popOut?.Video ?? Video;

    private bool HasVideo => Video.HasLiveChild || _popOut?.Video.HasLiveChild == true;

    private void TrackVideoWindow()
    {
        Video.ForgetDeadChild();
        _popOut?.Video.ForgetDeadChild();
        if (_popOut is { } pop && Video.HasLiveChild && pop.Video.HasHandle && pop.IsLoaded)
        {
            // Popped out before the video window existed in the pop-out (or the first move failed).
            pop.SetVideoVisible(true);
            pop.Video.UpdateLayout();
            Video.TransferTo(pop.Video);
        }
        if (!HasVideo && _runner.ProcessId is int pid)
        {
            var windows = Native.FindProcessWindows(pid);
            if (windows.Count > 0)
            {
                var host = ActiveHost;
                host.Visibility = Visibility.Visible;
                host.UpdateLayout();
                if (host.Adopt(windows[0]))
                    Log(_popOut != null ? "Video window shown in the pop-out window." : "Video window embedded.");
            }
        }
        UpdateVideoVisibility();
    }

    private void UpdateVideoVisibility()
    {
        var inMain = Video.HasLiveChild;
        var poppedOut = _popOut != null;
        var music = !inMain && !poppedOut && !_nowPlaying.IsEmpty && _status.State != ReceiverState.Mirroring;
        Video.Visibility = inMain ? Visibility.Visible : Visibility.Collapsed;
        PoppedOutPanel.Visibility = !inMain && poppedOut ? Visibility.Visible : Visibility.Collapsed;
        MusicPanel.Visibility = music ? Visibility.Visible : Visibility.Collapsed;
        // The small card is for when the stage shows something else (video, or the video popped out).
        NowPlayingCard.Visibility = !_nowPlaying.IsEmpty && !music ? Visibility.Visible : Visibility.Collapsed;
        Placeholder.Visibility = !inMain && !poppedOut && !music ? Visibility.Visible : Visibility.Collapsed;
        _popOut?.SetVideoVisible(_popOut.Video.HasLiveChild);
    }

    // ================= Pop-out window =================

    private void PopOut_Click(object sender, RoutedEventArgs e)
    {
        MarkBadgeSeen(PopOutBadge);
        TogglePopOut();
    }

    private void PopIn_Click(object sender, RoutedEventArgs e) => _popOut?.Close();

    private void TogglePopOut()
    {
        StopDrawing();
        if (_popOut != null)
        {
            _popOut.Close();
            return;
        }
        if (_cleanView) SetCleanView(false);

        var s = _settings;
        var w = new PopOutWindow
        {
            Width = Math.Max(240, s.PopOutWidth),
            Height = Math.Max(180, s.PopOutHeight),
            Topmost = s.PopOutTopmost,
            LockAspect = s.PopOutLockAspect,
            PinShortcutText = () => KeyName(HotkeyAction.AlwaysOnTop),
            PopInShortcutText = () => KeyName(HotkeyAction.PopOut),
            KeyForwarder = e => _hotkeys.HandleKeyDown(e),
        };
        w.LockAspectChanged += locked =>
        {
            _settings.PopOutLockAspect = locked;
            TrySaveSettings();
        };
        if (IsOnScreen(s.PopOutLeft, s.PopOutTop, w.Width, w.Height))
        {
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Left = s.PopOutLeft;
            w.Top = s.PopOutTop;
        }
        else
        {
            w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        w.UpdatePin();
        w.SetVideoVisible(false);
        w.PoppingIn += () => OnPopOutClosing(w);
        w.ContentRendered += (_, _) =>
        {
            // The pop-out's video host exists now: move the running video over.
            if (!Video.HasLiveChild || _popOut != w) return;
            w.SetVideoVisible(true);
            w.Video.UpdateLayout();
            if (Video.TransferTo(w.Video)) Log("Video popped out.");
            UpdateVideoVisibility();
        };
        _popOut = w;
        UpdateStatusUi(); // sets the pop-out header
        w.Show();
        UpdateVideoVisibility();
        UpdatePopOutUi();
        Dispatcher.BeginInvoke(FitToVideo, DispatcherPriority.Loaded);
    }

    private void OnPopOutClosing(PopOutWindow w)
    {
        var bounds = w.WindowState == WindowState.Normal ? new Rect(w.Left, w.Top, w.Width, w.Height) : w.RestoreBounds;
        _settings.PopOutLeft = bounds.Left;
        _settings.PopOutTop = bounds.Top;
        _settings.PopOutWidth = bounds.Width;
        _settings.PopOutHeight = bounds.Height;
        _settings.PopOutTopmost = w.Topmost;
        _settings.PopOutLockAspect = w.LockAspect;

        if (w.Video.HasLiveChild)
        {
            Video.Visibility = Visibility.Visible;
            Video.UpdateLayout();
            if (w.Video.TransferTo(Video)) Log("Video popped back in.");
        }
        _popOut = null;
        UpdateVideoVisibility();
        UpdatePopOutUi();
        TrySaveSettings();
        if (!_closing) Dispatcher.BeginInvoke(FitToVideo, DispatcherPriority.Loaded);
        if (!_closing && WindowState != WindowState.Minimized) Activate();
    }

    private void UpdatePopOutUi()
    {
        var popped = _popOut != null;
        PopOutIcon.Text = popped ? "\uE73F" : "\uE8A7";
        PopOutLabel.Text = popped ? "Pop in" : "Pop out";
        PopOutButton.ToolTip = (popped
            ? "Put the video back into this window"
            : "Open the video in its own window (you can pin it on top)") + Hint(HotkeyAction.PopOut);
    }

    private static bool IsOnScreen(double left, double top, double width, double height)
    {
        if (double.IsNaN(left) || double.IsNaN(top)) return false;
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        // At least the title bar has to be reachable.
        return screen.IntersectsWith(new Rect(left + 40, top, Math.Max(1, width - 80), 30));
    }

    // ================= Fit the window to the picture =================

    /// <summary>
    /// Gives the video area the picture's shape, so an upright iPhone or a turned iPad fills it.
    /// Keeps the video's height where it fits and the window on its screen; leaves maximized,
    /// full-screen and popped-out windows alone.
    /// </summary>
    private void FitToVideo()
    {
        var (vw, vh) = ((double)_status.VideoWidth, (double)_status.VideoHeight);
        if (vw <= 0 || vh <= 0 || App.ScreenshotMode) return;
        if (LiveControl.SwapsSides(_settings.Rotation)) (vw, vh) = (vh, vw);

        if (_popOut != null)
        {
            // The lock needs the shape even when the window shouldn't resize by itself.
            _popOut.Aspect = vw / vh;
            if (_settings.FitWindowToVideo || _popOut.LockAspect) _popOut.FitTo(vw / vh);
            return;
        }
        if (!_settings.FitWindowToVideo) return;
        if (WindowState != WindowState.Normal || !IsVisible) return;
        if (StageGrid.ActualWidth < 1 || StageGrid.ActualHeight < 1) return;

        var chromeW = ActualWidth - StageGrid.ActualWidth;
        var chromeH = ActualHeight - StageGrid.ActualHeight;
        var area = WorkAreaInDips(this);
        var maxW = area.Width - 16 - chromeW;
        var maxH = area.Height - 16 - chromeH;

        var h = Math.Min(StageGrid.ActualHeight, maxH);
        var w = h * vw / vh;
        if (w > maxW)
        {
            w = maxW;
            h = w * vh / vw;
        }
        var newW = Math.Max(MinWidth, Math.Round(chromeW + w));
        var newH = Math.Max(MinHeight, Math.Round(chromeH + h));
        if (Math.Abs(newW - ActualWidth) < 4 && Math.Abs(newH - ActualHeight) < 4) return;

        // Grow and shrink around the window's centre, then keep it on the screen.
        var left = Left + (ActualWidth - newW) / 2;
        var top = Top + (ActualHeight - newH) / 2;
        Width = newW;
        Height = newH;
        Left = Math.Clamp(left, area.Left, Math.Max(area.Left, area.Right - newW));
        Top = Math.Clamp(top, area.Top, Math.Max(area.Top, area.Bottom - newH));
    }

    /// <summary>The work area (screen minus taskbar) of the monitor a window is on, in WPF units.</summary>
    internal static Rect WorkAreaInDips(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        var px = System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(window);
        return new Rect(px.Left / dpi.DpiScaleX, px.Top / dpi.DpiScaleY, px.Width / dpi.DpiScaleX, px.Height / dpi.DpiScaleY);
    }
}
