using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using PadCast.Core;

namespace PadCast.Services;

/// <summary>
/// Keyboard shortcuts for the whole app. By default they are registered only while a PadCast window
/// is active (so they also work while the embedded video has focus, without stealing keys from other
/// apps). In global mode they stay registered in the background, e.g. for a Stream Deck.
/// </summary>
public sealed class HotkeyManager : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private sealed record Entry(int Id, HotkeyAction? Action, Func<Hotkey?> Binding, Action Run, Func<bool> Enabled);

    private readonly List<Entry> _entries = new();
    private readonly HashSet<int> _registered = new();
    private readonly List<string> _failed = new();
    private HwndSource? _source;
    private bool _appActive;
    private bool _suspended;

    /// <summary>Where custom bindings come from (action name → "Ctrl+S", empty = unbound).</summary>
    public Func<IReadOnlyDictionary<string, string>> Bindings { get; set; } = () => new Dictionary<string, string>();

    public bool Global { get; set; }

    /// <summary>Shortcuts that couldn't be registered (another app owns them) at the last refresh.</summary>
    public IReadOnlyList<string> Failed => _failed;

    public HotkeyManager(Window owner)
    {
        owner.SourceInitialized += (_, _) =>
        {
            _source = HwndSource.FromHwnd(new WindowInteropHelper(owner).Handle);
            _source.AddHook(Hook);
            Refresh();
        };
        owner.Closed += (_, _) => Dispose();
        var app = Application.Current;
        app.Activated += (_, _) => { _appActive = true; Refresh(); };
        app.Deactivated += (_, _) => { _appActive = false; Refresh(); };
    }

    public void Bind(HotkeyAction action, Action run, Func<bool>? enabled = null) =>
        _entries.Add(new Entry(_entries.Count + 1, action, () => HotkeyDefaults.Resolve(Bindings(), action),
            run, enabled ?? (() => true)));

    /// <summary>A shortcut that can't be changed (Esc to leave clean view).</summary>
    public void BindFixed(Hotkey key, Action run, Func<bool> enabled) =>
        _entries.Add(new Entry(_entries.Count + 1, null, () => key, run, enabled));

    /// <summary>The key a given action is bound to, for tooltips. Null when unbound.</summary>
    public Hotkey? KeyFor(HotkeyAction action) => HotkeyDefaults.Resolve(Bindings(), action);

    /// <summary>Stops all shortcuts, e.g. while the user records a new one in Settings.</summary>
    public bool Suspended
    {
        get => _suspended;
        set { _suspended = value; Refresh(); }
    }

    /// <summary>Re-registers everything for the current bindings, mode and state.</summary>
    public void Refresh()
    {
        if (_source == null) return;
        UnregisterAll();
        _failed.Clear();
        if (_suspended) return;
        var active = _appActive;
        foreach (var e in _entries)
        {
            // Esc is never global; everything else follows the mode.
            if (!(active || (Global && e.Action != null)) || !e.Enabled()) continue;
            if (e.Binding() is not { } hk || !TryGetVirtualKey(hk, out var vk)) continue;
            if (RegisterHotKey(_source.Handle, e.Id, (uint)hk.Modifiers | MOD_NOREPEAT, vk))
                _registered.Add(e.Id);
            else
                _failed.Add(hk.ToDisplayString());
        }
    }

    /// <summary>
    /// Fallback for keys Windows wouldn't register (e.g. F12): handles them while a PadCast window
    /// has keyboard focus. Call from PreviewKeyDown.
    /// </summary>
    public bool HandleKeyDown(KeyEventArgs e)
    {
        if (_suspended || FromKeyEvent(e) is not { } pressed) return false;
        foreach (var entry in _entries)
        {
            if (entry.Binding() == pressed && entry.Enabled())
            {
                entry.Run();
                return true;
            }
        }
        return false;
    }

    /// <summary>The combination in a key event, or null for a lone modifier key.</summary>
    public static Hotkey? FromKeyEvent(KeyEventArgs e)
    {
        var key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            Key.DeadCharProcessed => e.DeadCharProcessedKey,
            _ => e.Key,
        };
        var name = key.ToString();
        if (key == Key.None || Hotkey.IsModifierKeyName(name)) return null;
        return new Hotkey(CurrentModifiers(), name);
    }

    public static HotkeyModifiers CurrentModifiers()
    {
        var m = Keyboard.Modifiers;
        var mods = HotkeyModifiers.None;
        if (m.HasFlag(ModifierKeys.Control)) mods |= HotkeyModifiers.Ctrl;
        if (m.HasFlag(ModifierKeys.Alt)) mods |= HotkeyModifiers.Alt;
        if (m.HasFlag(ModifierKeys.Shift)) mods |= HotkeyModifiers.Shift;
        if (m.HasFlag(ModifierKeys.Windows) || Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin))
            mods |= HotkeyModifiers.Win;
        return mods;
    }

    private static bool TryGetVirtualKey(Hotkey hk, out uint vk)
    {
        vk = 0;
        if (!Enum.TryParse<Key>(hk.Key, out var key)) return false;
        vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        return vk != 0;
    }

    private void UnregisterAll()
    {
        if (_source == null) return;
        foreach (var id in _registered) UnregisterHotKey(_source.Handle, id);
        _registered.Clear();
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_HOTKEY) return IntPtr.Zero;
        var id = wParam.ToInt32();
        var entry = _entries.FirstOrDefault(k => k.Id == id);
        if (entry != null && entry.Enabled())
        {
            handled = true;
            entry.Run();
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
