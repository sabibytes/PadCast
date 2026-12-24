using System.Windows;

namespace PadCast;

public partial class MainWindow
{
    // ================= Window size and position =================

    /// <summary>Whether the window is maximized when it isn't minimized or in clean view.</summary>
    private bool _maximized;

    /// <summary>Opens the window where it was last time, if that's still on a screen.</summary>
    private void RestorePlacement()
    {
        var s = _settings;
        if (double.IsFinite(s.WindowWidth) && double.IsFinite(s.WindowHeight))
        {
            Width = Math.Clamp(s.WindowWidth, MinWidth, Math.Max(MinWidth, SystemParameters.VirtualScreenWidth));
            Height = Math.Clamp(s.WindowHeight, MinHeight, Math.Max(MinHeight, SystemParameters.VirtualScreenHeight));
        }
        if (IsOnScreen(s.WindowLeft, s.WindowTop, Width, Height))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = s.WindowLeft;
            Top = s.WindowTop;
        }
        _maximized = s.WindowMaximized;
        if (_maximized) WindowState = WindowState.Maximized;
    }

    private void RememberPlacement()
    {
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (bounds.IsEmpty || !double.IsFinite(bounds.Left + bounds.Top + bounds.Width + bounds.Height)) return;
        _settings.WindowLeft = bounds.Left;
        _settings.WindowTop = bounds.Top;
        _settings.WindowWidth = bounds.Width;
        _settings.WindowHeight = bounds.Height;
        _settings.WindowMaximized = _maximized;
    }

    /// <summary>PadCast was started again while it's already open.</summary>
    internal void BringToFront()
    {
        if (_closing) return;
        ShowFromTray();
        OpenDialog()?.Activate();
    }
}
