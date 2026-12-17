namespace PadCast.Core;

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Ctrl = 2,
    Shift = 4,
    Win = 8,
}

/// <summary>Things a keyboard shortcut can do. The order here is the order shown in Settings.</summary>
public enum HotkeyAction
{
    StartStop,
    CleanView,
    PopOut,
    AlwaysOnTop,
    Screenshot,
    Mute,
    VolumeUp,
    VolumeDown,
    ToggleLog,
    Draw,
}

/// <summary>
/// A key plus modifiers, e.g. "Ctrl+Shift+S". <see cref="Key"/> is the name of a WPF
/// <c>System.Windows.Input.Key</c> value ("F5", "D1", "OemPlus", "F13"…), so this stays UI-free.
/// </summary>
public readonly record struct Hotkey(HotkeyModifiers Modifiers, string Key)
{
    private static readonly (HotkeyModifiers Flag, string Name)[] ModifierNames =
    {
        (HotkeyModifiers.Ctrl, "Ctrl"), (HotkeyModifiers.Alt, "Alt"),
        (HotkeyModifiers.Shift, "Shift"), (HotkeyModifiers.Win, "Win"),
    };

    /// <summary>Stored form, e.g. "Ctrl+Shift+D1".</summary>
    public override string ToString() => Join(Key);

    /// <summary>Human form, e.g. "Ctrl+Shift+1".</summary>
    public string ToDisplayString() => Join(DisplayKey(Key));

    private string Join(string key)
    {
        var mods = Modifiers;
        return string.Join("+", ModifierNames.Where(m => mods.HasFlag(m.Flag)).Select(m => m.Name).Append(key));
    }

    public static bool TryParse(string? text, out Hotkey hotkey)
    {
        hotkey = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        var mods = HotkeyModifiers.None;
        for (var i = 0; i < parts.Length - 1; i++)
        {
            var mod = parts[i].ToLowerInvariant() switch
            {
                "ctrl" or "control" => HotkeyModifiers.Ctrl,
                "alt" => HotkeyModifiers.Alt,
                "shift" => HotkeyModifiers.Shift,
                "win" or "windows" => HotkeyModifiers.Win,
                _ => (HotkeyModifiers?)null,
            };
            if (mod == null) return false;
            mods |= mod.Value;
        }
        var key = parts[^1];
        if (key.Length == 0 || IsModifierKeyName(key)) return false;
        hotkey = new Hotkey(mods, key);
        return true;
    }

    public static Hotkey? Parse(string? text) => TryParse(text, out var h) ? h : null;

    /// <summary>True for WPF key names that are modifiers on their own (not allowed as the main key).</summary>
    public static bool IsModifierKeyName(string key) => key is "LeftCtrl" or "RightCtrl" or "LeftAlt"
        or "RightAlt" or "LeftShift" or "RightShift" or "LWin" or "RWin" or "System";

    public static string DisplayKey(string key) => key switch
    {
        _ when key.Length == 2 && key[0] == 'D' && char.IsDigit(key[1]) => key[1].ToString(),
        _ when key.StartsWith("NumPad") && key.Length == 7 => "Num " + key[6],
        "Return" or "Enter" => "Enter",
        "Next" or "PageDown" => "PageDown",
        "Prior" or "PageUp" => "PageUp",
        "Back" => "Backspace",
        "Capital" => "CapsLock",
        "OemPlus" => "+",
        "OemMinus" => "-",
        "OemComma" => ",",
        "OemPeriod" => ".",
        "Add" => "Num +",
        "Subtract" => "Num -",
        "Multiply" => "Num *",
        "Divide" => "Num /",
        "MediaPlayPause" => "Play/Pause",
        "MediaNextTrack" => "Next track",
        "MediaPreviousTrack" => "Previous track",
        "VolumeMute" => "Mute key",
        _ => key,
    };
}

public static class HotkeyDefaults
{
    public static readonly IReadOnlyDictionary<HotkeyAction, string> Bindings = new Dictionary<HotkeyAction, string>
    {
        [HotkeyAction.StartStop] = "F5",
        [HotkeyAction.CleanView] = "F11",
        [HotkeyAction.PopOut] = "Ctrl+P",
        [HotkeyAction.AlwaysOnTop] = "Ctrl+T",
        [HotkeyAction.Screenshot] = "Ctrl+Shift+S",
        [HotkeyAction.Mute] = "Ctrl+M",
        [HotkeyAction.VolumeUp] = "Ctrl+Up",
        [HotkeyAction.VolumeDown] = "Ctrl+Down",
        [HotkeyAction.ToggleLog] = "Ctrl+L",
        [HotkeyAction.Draw] = "Ctrl+D",
    };

    public static string Describe(HotkeyAction action) => action switch
    {
        HotkeyAction.StartStop => "Start / stop receiver",
        HotkeyAction.CleanView => "Clean view (fullscreen video)",
        HotkeyAction.PopOut => "Pop video out / back in",
        HotkeyAction.AlwaysOnTop => "Pop-out: always on top",
        HotkeyAction.Screenshot => "Screenshot",
        HotkeyAction.Mute => "Mute / unmute",
        HotkeyAction.VolumeUp => "Volume up",
        HotkeyAction.VolumeDown => "Volume down",
        HotkeyAction.ToggleLog => "Show / hide log",
        HotkeyAction.Draw => "Draw on the picture",
        _ => action.ToString(),
    };

    /// <summary>
    /// The binding for an action: the user's (possibly empty = unbound) entry, else the default.
    /// </summary>
    public static Hotkey? Resolve(IReadOnlyDictionary<string, string>? userBindings, HotkeyAction action)
    {
        if (userBindings != null && userBindings.TryGetValue(action.ToString(), out var custom))
            return Hotkey.Parse(custom);
        return Hotkey.Parse(Bindings[action]);
    }
}
