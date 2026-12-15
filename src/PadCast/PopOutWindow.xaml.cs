using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using PadCast.Interop;

namespace PadCast;

/// <summary>
/// The video in its own small window. Only opened with the pop-out button / shortcut; closing it
/// (or "Pop in") puts the video back into the main window.
/// </summary>
public partial class PopOutWindow : Window
{
    /// <summary>Raised while closing, before the video host is destroyed: move the video back now.</summary>
    public event Action? PoppingIn;

    public Func<string> PinShortcutText { get; set; } = () => "";
    public Func<string> PopInShortcutText { get; set; } = () => "";

    public PopOutWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => Native.UseDarkTitleBar(new WindowInteropHelper(this).Handle);
        Closing += (_, _) => PoppingIn?.Invoke();
        StateChanged += (_, _) => Frame.BorderThickness = new Thickness(WindowState == WindowState.Maximized ? 0 : 1);
        // With WindowStyle=None a maximized window would cover the taskbar and spill off-screen.
        MaxHeight = SystemParameters.MaximizedPrimaryScreenHeight;
        UpdatePin();
    }

    /// <summary>Gives the video area the picture's shape (width / height), keeping the window on its screen.</summary>
    public void FitTo(double aspect)
    {
        if (WindowState != WindowState.Normal || !IsVisible || Video.ActualWidth < 1 || Video.ActualHeight < 1) return;
        var chromeW = ActualWidth - Video.ActualWidth;
        var chromeH = ActualHeight - Video.ActualHeight;
        var area = MainWindow.WorkAreaInDips(this);
        var h = Math.Min(Video.ActualHeight, area.Height - 16 - chromeH);
        var w = h * aspect;
        if (w > area.Width - 16 - chromeW)
        {
            w = area.Width - 16 - chromeW;
            h = w / aspect;
        }
        var newW = Math.Max(MinWidth, Math.Round(chromeW + w));
        var newH = Math.Max(MinHeight, Math.Round(chromeH + h));
        if (Math.Abs(newW - ActualWidth) < 4 && Math.Abs(newH - ActualHeight) < 4) return;
        var left = Left + (ActualWidth - newW) / 2;
        var top = Top + (ActualHeight - newH) / 2;
        Width = newW;
        Height = newH;
        Left = Math.Clamp(left, area.Left, Math.Max(area.Left, area.Right - newW));
        Top = Math.Clamp(top, area.Top, Math.Max(area.Top, area.Bottom - newH));
    }

    public void SetVideoVisible(bool visible)
    {
        Video.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        Waiting.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
    }

    public void SetHeader(string text, string waitingText)
    {
        HeaderText.Text = text;
        WaitingText.Text = waitingText;
    }

    public void TogglePin()
    {
        Topmost = !Topmost;
        UpdatePin();
    }

    public void UpdatePin()
    {
        PinIcon.Text = Topmost ? "" : "";
        PinButton.ToolTip = (Topmost ? "Always on top: on – click to turn off" : "Keep this window on top of others")
                            + Shortcut(PinShortcutText());
        if (Topmost) PinButton.Background = (System.Windows.Media.Brush)FindResource("AccentSoft");
        else PinButton.ClearValue(BackgroundProperty);
        PopInButton.ToolTip = "Put the video back into the main window" + Shortcut(PopInShortcutText());
    }

    private static string Shortcut(string key) => key.Length == 0 ? "" : $" ({key})";

    private void Pin_Click(object sender, RoutedEventArgs e) => TogglePin();

    private void PopIn_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // Forward unhandled shortcuts to the main window (set by MainWindow).
        if (KeyForwarder?.Invoke(e) == true) e.Handled = true;
        base.OnPreviewKeyDown(e);
    }

    public Func<KeyEventArgs, bool>? KeyForwarder { get; set; }
}
