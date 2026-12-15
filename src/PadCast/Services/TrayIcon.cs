using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using PadCast.Interop;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace PadCast.Services;

/// <summary>
/// PadCast's icon in the notification area: shows the receiver state as a small dot on the icon,
/// left-click opens the window, right-click opens a menu in PadCast's own style.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Drawing.Icon _baseIcon;
    private Drawing.Icon? _stateIcon;
    private Color? _dot;
    private Action? _balloonAction;
    private ContextMenu? _openMenu;

    /// <summary>Left click (or "Show PadCast").</summary>
    public event Action? ShowRequested;
    /// <summary>Builds the right-click menu fresh each time, so it always matches the current state.</summary>
    public Func<ContextMenu>? MenuFactory { get; set; }

    public TrayIcon()
    {
        var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/PadCast.ico"))!.Stream;
        _baseIcon = new Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
        _icon = new Forms.NotifyIcon { Icon = _baseIcon, Text = "PadCast", Visible = true };
        _icon.MouseUp += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) ShowRequested?.Invoke();
            else if (e.Button == Forms.MouseButtons.Right) OpenMenu();
        };
        _icon.BalloonTipClicked += (_, _) =>
        {
            var action = _balloonAction ?? ShowRequested;
            _balloonAction = null;
            action?.Invoke();
        };
        _icon.BalloonTipClosed += (_, _) => _balloonAction = null;
    }

    /// <summary>Tooltip text and the state dot (null: no dot, for "stopped").</summary>
    public void SetState(string tooltip, Color? dot)
    {
        // The notification area cuts tooltips at 127 characters.
        _icon.Text = tooltip.Length > 127 ? tooltip[..126] + "…" : tooltip;
        if (dot == _dot) return;
        _dot = dot;
        var old = _stateIcon;
        _stateIcon = dot is { } c ? DrawDot(_baseIcon, c) : null;
        _icon.Icon = _stateIcon ?? _baseIcon;
        if (old != null) DestroyDrawnIcon(old);
    }

    /// <summary>
    /// A Windows notification from the icon. Clicking it runs <paramref name="onClick"/>, or shows PadCast.
    /// </summary>
    public void ShowMessage(string title, string text, Action? onClick = null)
    {
        _balloonAction = onClick;
        _icon.ShowBalloonTip(5000, title, text, Forms.ToolTipIcon.None);
    }

    private void OpenMenu()
    {
        if (MenuFactory == null) return;
        _openMenu?.SetCurrentValue(ContextMenu.IsOpenProperty, false);
        var menu = MenuFactory();
        menu.Placement = PlacementMode.MousePoint;
        menu.Opened += (_, _) =>
        {
            // Without this the menu stays open when you click elsewhere (Windows only closes
            // tray menus whose window is in the foreground).
            if (PresentationSource.FromVisual(menu) is HwndSource src) Native.SetForegroundWindow(src.Handle);
        };
        menu.Closed += (_, _) => { if (_openMenu == menu) _openMenu = null; };
        _openMenu = menu;
        menu.IsOpen = true;
    }

    /// <summary>The app icon with a status dot in the bottom-right corner, outlined so it reads on any taskbar.</summary>
    private static Drawing.Icon DrawDot(Drawing.Icon baseIcon, Color c)
    {
        var size = baseIcon.Width;
        using var bmp = new Drawing.Bitmap(size, size, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Drawing.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.DrawIcon(baseIcon, new Drawing.Rectangle(0, 0, size, size));
            var d = (float)Math.Round(size * 0.5);
            var ring = Math.Max(1.5f, size / 12f);
            var rect = new Drawing.RectangleF(size - d - 0.5f, size - d - 0.5f, d, d);
            using var outline = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 0x14, 0x17, 0x1F));
            g.FillEllipse(outline, rect);
            rect.Inflate(-ring, -ring);
            using var fill = new Drawing.SolidBrush(Drawing.Color.FromArgb(c.A, c.R, c.G, c.B));
            g.FillEllipse(fill, rect);
        }
        return Drawing.Icon.FromHandle(bmp.GetHicon());
    }

    private static void DestroyDrawnIcon(Drawing.Icon icon)
    {
        var handle = icon.Handle;
        icon.Dispose();
        Native.DestroyIcon(handle);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        if (_stateIcon != null) DestroyDrawnIcon(_stateIcon);
        _baseIcon.Dispose();
    }
}
