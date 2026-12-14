using System.Runtime.InteropServices;
using System.Windows.Interop;
using PadCast.Interop;
using static PadCast.Interop.Native;

namespace PadCast.Controls;

/// <summary>
/// A WPF element that "adopts" another process's window (UxPlay's video window)
/// and keeps it filling this element's area.
/// </summary>
public sealed class VideoHost : HwndHost
{
    private IntPtr _host;
    private IntPtr _child;
    private IntPtr _childOriginalStyle;
    private IntPtr _childOriginalExStyle;

    public IntPtr AdoptedWindow => _child;

    public bool HasLiveChild => _child != IntPtr.Zero && IsWindow(_child);

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        _host = CreateWindowEx(0, "static", "", WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN | WS_CLIPSIBLINGS,
            0, 0, 1, 1, hwndParent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (_host == IntPtr.Zero)
            throw new InvalidOperationException("Could not create the video host window: " + Marshal.GetLastWin32Error());
        return new HandleRef(this, _host);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        Release();
        DestroyWindow(hwnd.Handle);
        _host = IntPtr.Zero;
    }

    /// <summary>Moves the given top-level window inside this control.</summary>
    public bool Adopt(IntPtr window)
    {
        if (_host == IntPtr.Zero || window == IntPtr.Zero) return false;
        if (window == _child) return true;
        Release();

        _childOriginalStyle = GetWindowLongPtr(window, GWL_STYLE);
        _childOriginalExStyle = GetWindowLongPtr(window, GWL_EXSTYLE);

        var style = (uint)_childOriginalStyle.ToInt64();
        style &= ~(WS_POPUP | WS_CAPTION | WS_THICKFRAME | WS_SYSMENU | WS_MINIMIZEBOX | WS_MAXIMIZEBOX);
        style |= WS_CHILD | WS_VISIBLE;
        SetWindowLongPtr(window, GWL_STYLE, new IntPtr(style));

        var ex = (uint)_childOriginalExStyle.ToInt64();
        ex &= ~(WS_EX_APPWINDOW | WS_EX_WINDOWEDGE | WS_EX_CLIENTEDGE | WS_EX_DLGMODALFRAME);
        SetWindowLongPtr(window, GWL_EXSTYLE, new IntPtr(ex));

        if (SetParent(window, _host) == IntPtr.Zero && Marshal.GetLastWin32Error() != 0)
        {
            SetWindowLongPtr(window, GWL_STYLE, _childOriginalStyle);
            SetWindowLongPtr(window, GWL_EXSTYLE, _childOriginalExStyle);
            return false;
        }

        _child = window;
        FitChild(SWP_FRAMECHANGED | SWP_SHOWWINDOW);
        return true;
    }

    /// <summary>Gives the adopted window back to the desktop as a normal window.</summary>
    public void Release()
    {
        if (_child != IntPtr.Zero && IsWindow(_child))
        {
            SetParent(_child, IntPtr.Zero);
            SetWindowLongPtr(_child, GWL_STYLE, _childOriginalStyle);
            SetWindowLongPtr(_child, GWL_EXSTYLE, _childOriginalExStyle);
            SetWindowPos(_child, IntPtr.Zero, 100, 100, 1280, 960, SWP_NOZORDER | SWP_FRAMECHANGED | SWP_SHOWWINDOW);
        }
        _child = IntPtr.Zero;
    }

    /// <summary>Forgets a child window that has already been destroyed (e.g. UxPlay closed it).</summary>
    public void ForgetDeadChild()
    {
        if (_child != IntPtr.Zero && !IsWindow(_child)) _child = IntPtr.Zero;
    }

    private void FitChild(uint extraFlags = 0)
    {
        if (_child == IntPtr.Zero || _host == IntPtr.Zero) return;
        // The client rect is in physical pixels, so this is correct at any DPI scaling.
        GetClientRect(_host, out var rc);
        SetWindowPos(_child, IntPtr.Zero, 0, 0, Math.Max(1, rc.Width), Math.Max(1, rc.Height),
            SWP_NOZORDER | SWP_NOACTIVATE | extraFlags);
    }

    protected override IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_SIZE) FitChild();
        return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
    }
}
