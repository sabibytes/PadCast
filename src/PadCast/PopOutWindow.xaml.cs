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
        SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(WndProc);
        Loaded += (_, _) => UpdateLock();
        StateChanged += (_, _) => Frame.BorderThickness = new Thickness(WindowState == WindowState.Maximized ? 0 : 1);
        // With WindowStyle=None a maximized window would cover the taskbar and spill off-screen.
        MaxHeight = SystemParameters.MaximizedPrimaryScreenHeight;
        UpdatePin();
    }

    /// <summary>While on, resizing keeps the picture's shape, so there are never black bars.</summary>
    public bool LockAspect { get; set; } = true;

    /// <summary>Raised when the lock is switched, so the choice can be saved.</summary>
    public event Action<bool>? LockAspectChanged;

    /// <summary>The picture's width / height, once known.</summary>
    public double? Aspect { get; set; }

    private void Lock_Click(object sender, RoutedEventArgs e)
    {
        LockAspect = !LockAspect;
        UpdateLock();
        LockAspectChanged?.Invoke(LockAspect);
        if (LockAspect && Aspect is double a) FitTo(a);
    }

    private void UpdateLock()
    {
        LockIcon.Text = LockAspect ? "\uE72E" : "\uE785";
        LockButton.ToolTip = LockAspect
            ? "Keeping the picture's shape while you resize: click to resize freely"
            : "Resize freely: click to keep the picture's shape";
        if (LockAspect) LockButton.Background = (System.Windows.Media.Brush)FindResource("AccentSoft");
        else LockButton.ClearValue(BackgroundProperty);
    }

    private const int WM_SIZING = 0x0214;

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    /// <summary>Corrects the frame while the user drags an edge, so the video area keeps the picture's shape.</summary>
    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_SIZING || !LockAspect || Aspect is not double aspect || aspect <= 0
            || Video.ActualWidth < 1 || Video.ActualHeight < 1)
            return IntPtr.Zero;

        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
        // Title bar and border around the video, in pixels.
        var chromeW = (ActualWidth - Video.ActualWidth) * dpi.DpiScaleX;
        var chromeH = (ActualHeight - Video.ActualHeight) * dpi.DpiScaleY;
        var r = System.Runtime.InteropServices.Marshal.PtrToStructure<RECT>(lParam);
        var edge = wParam.ToInt32();
        double w = r.Right - r.Left, h = r.Bottom - r.Top;

        if (edge is 3 or 6) // top or bottom edge: the height leads
        {
            r.Right = r.Left + (int)Math.Round((h - chromeH) * aspect + chromeW);
        }
        else // left, right or a corner: the width leads
        {
            var newH = (int)Math.Round((w - chromeW) / aspect + chromeH);
            if (edge is 4 or 5) r.Top = r.Bottom - newH; // top corners grow upwards
            else r.Bottom = r.Top + newH;
        }
        System.Runtime.InteropServices.Marshal.StructureToPtr(r, lParam, false);
        handled = true;
        return new IntPtr(1);
    }

    /// <summary>Gives the video area the picture's shape (width / height), keeping the window on its screen.</summary>
    public void FitTo(double aspect)
    {
        Aspect = aspect;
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
