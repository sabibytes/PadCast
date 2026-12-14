using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace PadCast.Services;

/// <summary>
/// Hotkeys that also work while the embedded video (a window of another process) has keyboard focus.
/// They are registered only while PadCast is the active window, so they don't steal keys from other apps.
/// </summary>
public sealed class WindowHotkeys : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private readonly Window _window;
    private readonly List<(int Id, uint Mods, Key Key, Action Action, Func<bool> Enabled)> _keys = new();
    private readonly HashSet<int> _registered = new();
    private HwndSource? _source;

    public WindowHotkeys(Window window)
    {
        _window = window;
        window.SourceInitialized += (_, _) =>
        {
            _source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
            _source.AddHook(Hook);
        };
        window.Activated += (_, _) => Refresh();
        window.Deactivated += (_, _) => UnregisterAll();
        window.Closed += (_, _) => Dispose();
    }

    public void Add(Key key, bool ctrl, Action action, Func<bool>? enabled = null) =>
        _keys.Add((_keys.Count + 1, ctrl ? MOD_CONTROL : 0, key, action, enabled ?? (() => true)));

    /// <summary>Re-registers keys whose enabled-state may have changed. Call after state changes.</summary>
    public void Refresh()
    {
        if (_source == null || !_window.IsActive) return;
        foreach (var k in _keys)
        {
            var want = k.Enabled();
            if (want && !_registered.Contains(k.Id))
            {
                var vk = (uint)KeyInterop.VirtualKeyFromKey(k.Key);
                if (RegisterHotKey(_source.Handle, k.Id, k.Mods | MOD_NOREPEAT, vk)) _registered.Add(k.Id);
            }
            else if (!want && _registered.Remove(k.Id))
            {
                UnregisterHotKey(_source.Handle, k.Id);
            }
        }
    }

    private void UnregisterAll()
    {
        if (_source == null) return;
        foreach (var id in _registered) UnregisterHotKey(_source.Handle, id);
        _registered.Clear();
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY)
        {
            var id = wParam.ToInt32();
            foreach (var k in _keys)
            {
                if (k.Id == id && k.Enabled())
                {
                    handled = true;
                    k.Action();
                    break;
                }
            }
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        UnregisterAll();
        _source?.RemoveHook(Hook);
        _source = null;
    }
}
