using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;

namespace PadCast;

/// <summary>
/// Pen and highlighter over the video. The video is another process's window inside PadCast's, and WPF
/// can't draw on top of it (airspace), so this is a separate see-through window kept exactly over the video.
/// Screenshots capture the screen, so they include the drawing.
/// </summary>
public partial class DrawOverlay : Window
{
    private static readonly (string Name, Color Color, Key Key)[] Palette =
    [
        ("Red", Color.FromRgb(0xFF, 0x4D, 0x5E), Key.D1),
        ("Yellow", Color.FromRgb(0xFF, 0xD2, 0x3F), Key.D2),
        ("Green", Color.FromRgb(0x3D, 0xDC, 0x97), Key.D3),
        ("Blue", Color.FromRgb(0x2F, 0xB8, 0xFF), Key.D4),
        ("White", Colors.White, Key.D5),
        ("Black", Color.FromRgb(0x14, 0x17, 0x1F), Key.D6),
    ];

    private readonly FrameworkElement _target;
    private readonly Window _host;
    private readonly Func<KeyEventArgs, bool> _forwardKey;
    private readonly List<(StrokeCollection Added, StrokeCollection Removed)> _history = [];
    private bool _undoing;
    private Color _color = Palette[0].Color;
    private Rect _placed = Rect.Empty;

    /// <summary>The element the overlay covers (the video).</summary>
    public FrameworkElement Target => _target;

    /// <summary>Raised when the user leaves drawing (Done or Esc).</summary>
    public event Action? Finished;

    public DrawOverlay(FrameworkElement target, Func<KeyEventArgs, bool> forwardKey)
    {
        InitializeComponent();
        _target = target;
        _host = GetWindow(target) ?? throw new InvalidOperationException("The video isn't in a window.");
        _forwardKey = forwardKey;
        Owner = _host;

        foreach (var (name, color, key) in Palette)
        {
            var swatch = new RadioButton
            {
                Style = (Style)FindResource("Swatch"),
                Background = new SolidColorBrush(color),
                IsChecked = color == _color,
                ToolTip = $"{name} ({key.ToString()[1..]})",
            };
            System.Windows.Automation.AutomationProperties.SetName(swatch, name);
            swatch.Checked += (_, _) => { _color = color; ApplyTool(); };
            SwatchPanel.Children.Add(swatch);
        }

        Ink.Strokes.StrokesChanged += OnStrokesChanged;
        ApplyTool();
        UpdateButtons();

        _host.LocationChanged += Follow;
        _host.SizeChanged += Follow;
        _host.StateChanged += Follow;
        _target.LayoutUpdated += Follow;
        _target.IsVisibleChanged += FollowVisible;
        Loaded += (_, _) => Follow(null, EventArgs.Empty);
        Closed += (_, _) =>
        {
            _host.LocationChanged -= Follow;
            _host.SizeChanged -= Follow;
            _host.StateChanged -= Follow;
            _target.LayoutUpdated -= Follow;
            _target.IsVisibleChanged -= FollowVisible;
        };
    }

    private void FollowVisible(object? sender, DependencyPropertyChangedEventArgs e) => Follow(sender, EventArgs.Empty);

    /// <summary>Puts the overlay exactly over the video; hides it while the window is minimized.</summary>
    private void Follow(object? sender, EventArgs e)
    {
        if (_host.WindowState == WindowState.Minimized || !_target.IsVisible || _target.ActualWidth < 1
            || PresentationSource.FromVisual(_target) == null)
        {
            if (IsVisible) Hide();
            return;
        }
        // Screen pixels of the video, then this window's own units (both windows share the monitor's DPI).
        var topLeft = _target.PointToScreen(new Point(0, 0));
        var bottomRight = _target.PointToScreen(new Point(_target.ActualWidth, _target.ActualHeight));
        var dpi = VisualTreeHelper.GetDpi(_target);
        var r = new Rect(topLeft.X / dpi.DpiScaleX, topLeft.Y / dpi.DpiScaleY,
                         (bottomRight.X - topLeft.X) / dpi.DpiScaleX, (bottomRight.Y - topLeft.Y) / dpi.DpiScaleY);
        // LayoutUpdated fires often: only move when the video actually moved.
        if (r != _placed)
        {
            _placed = r;
            Left = r.Left;
            Top = r.Top;
            Width = r.Width;
            Height = r.Height;
        }
        if (!IsVisible) Show();
    }

    private void Tool_Checked(object sender, RoutedEventArgs e) => ApplyTool();

    private void ApplyTool()
    {
        if (Ink == null || HighlighterTool == null || EraserTool == null) return; // still loading the XAML
        if (EraserTool.IsChecked == true)
        {
            Ink.EditingMode = InkCanvasEditingMode.EraseByStroke;
            Ink.Cursor = Cursors.Cross;
            return;
        }
        var highlighter = HighlighterTool.IsChecked == true;
        Ink.EditingMode = InkCanvasEditingMode.Ink;
        Ink.Cursor = Cursors.Pen;
        Ink.DefaultDrawingAttributes = new DrawingAttributes
        {
            Color = _color,
            Width = highlighter ? 6 : 4,
            Height = highlighter ? 22 : 4,
            StylusTip = highlighter ? StylusTip.Rectangle : StylusTip.Ellipse,
            IsHighlighter = highlighter,
            FitToCurve = true,
        };
    }

    // ================= Undo =================

    private void OnStrokesChanged(object? sender, StrokeCollectionChangedEventArgs e)
    {
        if (_undoing) return;
        _history.Add((e.Added, e.Removed));
        UpdateButtons();
    }

    private void Undo()
    {
        if (_history.Count == 0) return;
        var (added, removed) = _history[^1];
        _history.RemoveAt(_history.Count - 1);
        _undoing = true;
        try
        {
            foreach (var s in added) Ink.Strokes.Remove(s);
            Ink.Strokes.Add(removed);
        }
        finally { _undoing = false; }
        UpdateButtons();
    }

    private void Clear()
    {
        if (Ink.Strokes.Count == 0) return;
        var all = Ink.Strokes.Clone();
        _undoing = true;
        try { Ink.Strokes.Clear(); }
        finally { _undoing = false; }
        _history.Add((new StrokeCollection(), all)); // Undo brings it all back
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        UndoButton.IsEnabled = _history.Count > 0;
        ClearButton.IsEnabled = Ink.Strokes.Count > 0;
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => Undo();
    private void Clear_Click(object sender, RoutedEventArgs e) => Clear();
    private void Done_Click(object sender, RoutedEventArgs e) => Finish();

    public void Finish()
    {
        Finished?.Invoke();
        Close();
    }

    // ================= Moving the toolbar =================

    private Point? _dragFrom;

    private void Bar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled) return; // a button took the click
        _dragFrom = e.GetPosition(this);
        Bar.CaptureMouse();
        e.Handled = true;
    }

    private void Bar_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragFrom is not { } from) return;
        var now = e.GetPosition(this);
        _dragFrom = now;
        // Keep the whole toolbar inside the video.
        var home = Bar.TranslatePoint(new Point(-BarOffset.X, -BarOffset.Y), this);
        BarOffset.X = Fit(BarOffset.X + now.X - from.X, -home.X, ActualWidth - home.X - Bar.ActualWidth);
        BarOffset.Y = Fit(BarOffset.Y + now.Y - from.Y, -home.Y, ActualHeight - home.Y - Bar.ActualHeight);
    }

    /// <summary>Like Math.Clamp, but never throws when the video is smaller than the toolbar.</summary>
    private static double Fit(double v, double min, double max) => Math.Max(min, Math.Min(max, v));

    private void Bar_MouseUp(object sender, MouseButtonEventArgs e)
    {
        _dragFrom = null;
        Bar.ReleaseMouseCapture();
    }

    // ================= Keys =================

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        switch (e.Key)
        {
            case Key.Escape: Finish(); break;
            case Key.Z when ctrl: Undo(); break;
            case Key.Delete or Key.Back when !ctrl: Clear(); break;
            case Key.P when Keyboard.Modifiers == ModifierKeys.None: PenTool.IsChecked = true; break;
            case Key.H when Keyboard.Modifiers == ModifierKeys.None: HighlighterTool.IsChecked = true; break;
            case Key.E when Keyboard.Modifiers == ModifierKeys.None: EraserTool.IsChecked = true; break;
            case >= Key.D1 and <= Key.D6 when Keyboard.Modifiers == ModifierKeys.None:
                ((RadioButton)SwatchPanel.Children[e.Key - Key.D1]).IsChecked = true;
                break;
            default:
                // Everything else (F11, Ctrl+Shift+S, Ctrl+D…) works as in the main window.
                if (_forwardKey(e)) e.Handled = true;
                base.OnPreviewKeyDown(e);
                return;
        }
        e.Handled = true;
    }

    // ================= Screenshot demo =================

    /// <summary>A few strokes over the demo picture, for the screenshot.</summary>
    internal void Demo()
    {
        Stroke Line(Color c, bool highlighter, params Point[] pts) => new(new StylusPointCollection(pts))
        {
            DrawingAttributes = new DrawingAttributes
            {
                Color = c, IsHighlighter = highlighter, FitToCurve = true,
                Width = highlighter ? 6 : 4, Height = highlighter ? 22 : 4,
                StylusTip = highlighter ? StylusTip.Rectangle : StylusTip.Ellipse,
            },
        };
        var w = _target.ActualWidth;
        var h = _target.ActualHeight;
        var ring = new List<Point>();
        for (var a = 0.0; a <= Math.PI * 2.1; a += 0.15)
            ring.Add(new Point(w * 0.62 + Math.Cos(a) * w * 0.13, h * 0.52 + Math.Sin(a) * h * 0.13));
        Ink.Strokes.Add(Line(Palette[0].Color, false, ring.ToArray()));
        Ink.Strokes.Add(Line(Palette[1].Color, true, new Point(w * 0.18, h * 0.3), new Point(w * 0.42, h * 0.3)));
        // An arrow pointing at the circle.
        var tip = new Point(w * 0.5, h * 0.6);
        Ink.Strokes.Add(Line(Palette[0].Color, false, new Point(w * 0.3, h * 0.8), new Point(w * 0.4, h * 0.71), tip));
        Ink.Strokes.Add(Line(Palette[0].Color, false, new Point(tip.X - w * 0.045, tip.Y + h * 0.005), tip,
                             new Point(tip.X - w * 0.012, tip.Y + h * 0.06)));
    }
}
