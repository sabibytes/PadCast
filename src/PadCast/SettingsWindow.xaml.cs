using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using PadCast.Core;
using PadCast.Interop;
using PadCast.Services;

namespace PadCast;

/// <summary>App settings. Works on a copy; nothing changes unless the user presses Save.</summary>
public partial class SettingsWindow : Window
{
    public ReceiverSettings Result { get; }

    private readonly Dictionary<HotkeyAction, string> _bindings = new();
    private readonly Dictionary<HotkeyAction, Button> _keyButtons = new();
    private readonly Version _version;
    private HotkeyAction? _capturing;

    /// <summary>Called with true while a shortcut is being recorded, so the app's shortcuts pause.</summary>
    public Action<bool>? SuspendHotkeys { get; set; }

    /// <summary>Runs an update check from the "Check now" button; returns a message to show.</summary>
    public Func<Task<string>>? CheckForUpdatesNow { get; set; }

    public Action? ShowWhatsNew { get; set; }

    public SettingsWindow(ReceiverSettings settings, Version version)
    {
        InitializeComponent();
        Result = settings.Clone();
        _version = version;
        SourceInitialized += (_, _) => Native.UseDarkTitleBar(new WindowInteropHelper(this).Handle);
        Closed += (_, _) => SuspendHotkeys?.Invoke(false);

        var s = Result;
        AutostartCheck.IsChecked = s.StartWithWindows;
        StartReceiverCheck.IsChecked = s.StartReceiverOnLaunch;
        UpdatesCheck.IsChecked = s.CheckForUpdates;
        RotateCombo.SelectedIndex = (int)s.Rotation;
        FlipCombo.SelectedIndex = (int)s.Flip;
        MusicCheck.IsChecked = s.MusicMode;
        StatsCheck.IsChecked = s.ShowStreamStats;
        ConnectSoundCheck.IsChecked = s.ConnectSound;
        GlobalKeysCheck.IsChecked = s.GlobalHotkeys;
        VersionRun.Text = "v" + version.ToString(3);

        foreach (var action in Enum.GetValues<HotkeyAction>())
            _bindings[action] = HotkeyDefaults.Resolve(s.KeyBindings, action)?.ToString() ?? "";
        BuildKeyRows();
    }

    // ================= Shortcuts =================

    private void BuildKeyRows()
    {
        var row = 0;
        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            KeyGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock
            {
                Text = HotkeyDefaults.Describe(action), VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 3, 10, 3),
            };
            var button = new Button { Style = (Style)FindResource("KeyButton"), Margin = new Thickness(0, 3, 4, 3), Tag = action };
            button.Click += (_, _) => StartCapture(action);
            button.LostKeyboardFocus += (_, _) => { if (_capturing == action) EndCapture(); };
            var reset = new Button
            {
                Style = (Style)FindResource("GhostButton"), Tag = action, Padding = new Thickness(7, 5, 7, 5),
                ToolTip = "Default: " + Hotkey.Parse(HotkeyDefaults.Bindings[action])!.Value.ToDisplayString(),
                Content = new TextBlock { Style = (Style)FindResource("Icon"), Text = "", FontSize = 12 },
            };
            reset.Click += (_, _) => SetBinding(action, HotkeyDefaults.Bindings[action]);
            Grid.SetRow(label, row);
            Grid.SetRow(button, row);
            Grid.SetColumn(button, 1);
            Grid.SetRow(reset, row);
            Grid.SetColumn(reset, 2);
            KeyGrid.Children.Add(label);
            KeyGrid.Children.Add(button);
            KeyGrid.Children.Add(reset);
            _keyButtons[action] = button;
            row++;
        }
        RefreshKeyButtons();
    }

    private void RefreshKeyButtons()
    {
        foreach (var (action, button) in _keyButtons)
        {
            if (_capturing == action) continue;
            var hk = Hotkey.Parse(_bindings[action]);
            button.Content = hk?.ToDisplayString() ?? "Not set";
            button.Opacity = hk == null ? 0.6 : 1;
            button.ClearValue(BorderBrushProperty);
        }
    }

    private void StartCapture(HotkeyAction action)
    {
        if (_capturing != null) EndCapture();
        _capturing = action;
        SuspendHotkeys?.Invoke(true);
        var button = _keyButtons[action];
        button.Content = "Press keys…";
        button.Opacity = 1;
        button.BorderBrush = (System.Windows.Media.Brush)FindResource("Accent");
        button.Focus();
    }

    private void EndCapture()
    {
        _capturing = null;
        SuspendHotkeys?.Invoke(false);
        RefreshKeyButtons();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (_capturing is not { } action)
        {
            base.OnPreviewKeyDown(e);
            return;
        }
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = HotkeyManager.CurrentModifiers();

        if (key == Key.Escape && mods == HotkeyModifiers.None)
        {
            EndCapture();
            return;
        }
        if ((key == Key.Back || key == Key.Delete) && mods == HotkeyModifiers.None)
        {
            SetBinding(action, "");
            EndCapture();
            return;
        }
        if (HotkeyManager.FromKeyEvent(e) is not { } hk)
        {
            // Only modifiers so far: show what's held.
            _keyButtons[action].Content = new Hotkey(mods, "…").ToDisplayString();
            return;
        }
        if (hk.Key is "Tab" or "Escape" && mods is HotkeyModifiers.None or HotkeyModifiers.Shift)
        {
            ShowNote($"{hk.ToDisplayString()} can't be a shortcut on its own. Add Ctrl or Alt.");
            return;
        }
        SetBinding(action, hk.ToString());
        EndCapture();
    }

    private void SetBinding(HotkeyAction action, string value)
    {
        var note = "";
        if (value.Length > 0)
        {
            foreach (var other in _bindings.Keys.ToList())
            {
                if (other != action && Hotkey.Parse(_bindings[other]) is { } h && h.ToString() == value)
                {
                    _bindings[other] = "";
                    note = $"{Hotkey.Parse(value)!.Value.ToDisplayString()} was used by \"{HotkeyDefaults.Describe(other)}\" – that one is now not set.";
                }
            }
            if (value == "F12")
                note = "Windows reserves F12, so it only works while PadCast is the active window.";
        }
        _bindings[action] = value;
        ShowNote(note);
        RefreshKeyButtons();
    }

    private void ShowNote(string text)
    {
        KeyNote.Text = text;
        KeyNote.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ResetKeys_Click(object sender, RoutedEventArgs e)
    {
        foreach (var action in Enum.GetValues<HotkeyAction>()) _bindings[action] = HotkeyDefaults.Bindings[action];
        ShowNote("");
        RefreshKeyButtons();
    }

    // ================= Buttons =================

    private async void CheckNow_Click(object sender, RoutedEventArgs e)
    {
        if (CheckForUpdatesNow == null) return;
        CheckNowButton.IsEnabled = false;
        UpdateResult.Text = "Checking…";
        UpdateResult.Text = await CheckForUpdatesNow();
        CheckNowButton.IsEnabled = true;
    }

    private void WhatsNew_Click(object sender, RoutedEventArgs e) => ShowWhatsNew?.Invoke();

    private void GitHub_Click(object sender, RoutedEventArgs e) => WhatsNew.OpenUrl("https://github.com/" + AppUpdate.Repo);

    private void Support_Click(object sender, RoutedEventArgs e) => WhatsNew.OpenUrl(App.SupportUrl);

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var s = Result;
        s.StartWithWindows = AutostartCheck.IsChecked == true;
        s.StartReceiverOnLaunch = StartReceiverCheck.IsChecked == true;
        s.CheckForUpdates = UpdatesCheck.IsChecked == true;
        s.Rotation = (VideoRotation)Math.Max(0, RotateCombo.SelectedIndex);
        s.Flip = (VideoFlip)Math.Max(0, FlipCombo.SelectedIndex);
        s.MusicMode = MusicCheck.IsChecked == true;
        s.ShowStreamStats = StatsCheck.IsChecked == true;
        s.ConnectSound = ConnectSoundCheck.IsChecked == true;
        s.GlobalHotkeys = GlobalKeysCheck.IsChecked == true;

        // Store only what differs from the defaults, so future default changes still reach users.
        s.KeyBindings = _bindings
            .Where(kv => kv.Value != HotkeyDefaults.Bindings[kv.Key])
            .ToDictionary(kv => kv.Key.ToString(), kv => kv.Value);

        DialogResult = true;
    }
}
