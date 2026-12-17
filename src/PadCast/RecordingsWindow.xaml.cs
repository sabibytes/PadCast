using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.VisualBasic.FileIO;
using PadCast.Core;
using PadCast.Interop;

namespace PadCast;

/// <summary>One line in the recordings list.</summary>
public sealed class RecordingRow : INotifyPropertyChanged
{
    public RecordingRow(RecordingFile file) => File = file;

    public RecordingFile File { get; private set; }
    public string Path => File.Path;
    public string FileName => System.IO.Path.GetFileName(File.Path);

    /// <summary>UxPlay's own names ("PadCast_2026-…H265.AAC") are shown as "2026-12-15 18-20".</summary>
    public string Title => RecordingLibrary.IsRawName(File.Path)
        ? System.IO.Path.GetFileNameWithoutExtension(RecordingLibrary.FriendlyName(File.Started, null))
        : File.Title;

    private bool _isLive;
    public bool IsLive { get => _isLive; set { _isLive = value; Changed(nameof(IsLive)); Changed(nameof(IsDone)); Changed(nameof(Badge)); Changed(nameof(HasBadge)); Changed(nameof(Details)); Changed(nameof(DetailsBrush)); } }
    public bool IsDone => !IsLive;

    private TimeSpan _liveLength;
    public TimeSpan LiveLength { get => _liveLength; set { _liveLength = value; Changed(nameof(Badge)); } }

    public string Badge => IsLive ? RecordingTracker.FormatDuration(LiveLength)
        : File.Length is { } l ? RecordingTracker.FormatDuration(l) : "";
    public bool HasBadge => Badge.Length > 0;

    public string Details => (IsLive ? "Recording now" : RecordingLibrary.When(File.Started, DateTime.Now))
                             + "    " + RecordingTracker.FormatSize(File.Size)
                             + (!IsLive && File.Length == null ? "    can't be played (not finished)" : "");
    public Brush DetailsBrush => (Brush)Application.Current.FindResource(IsLive ? "Danger" : "Muted");

    private ImageSource? _thumbnail;
    public ImageSource? Thumbnail { get => _thumbnail; set { _thumbnail = value; Changed(nameof(Thumbnail)); } }

    private bool _isRenaming;
    public bool IsRenaming { get => _isRenaming; set { _isRenaming = value; Changed(nameof(IsRenaming)); } }

    public void Update(RecordingFile file)
    {
        File = file;
        foreach (var p in new[] { nameof(Path), nameof(FileName), nameof(Title), nameof(Badge), nameof(HasBadge), nameof(Details) })
            Changed(p);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}

public partial class RecordingsWindow : Window
{
    private readonly string _folder;
    private readonly Func<(string File, DateTime Start)?> _live;
    private readonly List<RecordingRow> _rows = [];
    private readonly Dictionary<(string, DateTime), ImageSource> _thumbs = new(StringTupleComparer.Instance);
    private readonly DispatcherTimer _refreshSoon;
    private readonly DispatcherTimer _tick;
    private FileSystemWatcher? _watcher;
    private bool _demo;
    private int _listing;

    public RecordingsWindow(string folder, Func<(string File, DateTime Start)?> live)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => Native.UseDarkTitleBar(new WindowInteropHelper(this).Handle);
        _folder = folder;
        _live = live;
        _refreshSoon = new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background,
                                           (_, _) => { _refreshSoon!.Stop(); _ = Reload(); }, Dispatcher) { IsEnabled = false };
        _tick = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => UpdateLive(), Dispatcher) { IsEnabled = false };
        List.ItemsSource = _rows;
        ShowHint();
        Loaded += async (_, _) =>
        {
            if (_demo) return;
            Watch();
            await Reload();
            if (_rows.Count > 0) { List.SelectedIndex = 0; FocusSelected(); }
        };
        Closed += (_, _) => { _watcher?.Dispose(); _tick.Stop(); _refreshSoon.Stop(); };
    }

    /// <summary>The list changed (a recording started, ended or was renamed): read the folder again shortly.</summary>
    public void Refresh()
    {
        if (_demo) return;
        _refreshSoon.Stop();
        _refreshSoon.Start();
    }

    private void Watch()
    {
        try
        {
            if (!Directory.Exists(_folder)) return;
            _watcher = new FileSystemWatcher(_folder) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName };
            FileSystemEventHandler soon = (_, _) => Dispatcher.BeginInvoke(Refresh);
            _watcher.Created += soon;
            _watcher.Deleted += soon;
            _watcher.Renamed += (_, _) => Dispatcher.BeginInvoke(Refresh);
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { _watcher = null; }
    }

    private async Task Reload()
    {
        var run = ++_listing;
        var files = await Task.Run(() => RecordingLibrary.List(_folder));
        if (run != _listing) return;

        var selected = (List.SelectedItem as RecordingRow)?.Path;
        var renaming = _rows.FirstOrDefault(r => r.IsRenaming);
        if (renaming != null) return; // don't pull the row out from under the text box; the rename reloads after
        _rows.Clear();
        _rows.AddRange(files.Select(f => new RecordingRow(f)));
        foreach (var r in _rows)
            if (_thumbs.TryGetValue((r.Path, LastWrite(r.Path)), out var t)) r.Thumbnail = t;
        List.Items.Refresh();
        if (selected != null && _rows.FirstOrDefault(r => SamePath(r.Path, selected)) is { } again)
            List.SelectedItem = again;
        UpdateLive();
        UpdateSummary();
        LoadThumbnails();
    }

    private void UpdateLive()
    {
        if (_demo) return;
        var live = _live();
        foreach (var r in _rows)
        {
            var on = live is { } l && SamePath(r.Path, l.File);
            if (r.IsLive != on) r.IsLive = on;
            if (on) r.LiveLength = DateTime.Now - live!.Value.Start;
        }
        _tick.IsEnabled = live != null;
    }

    private void UpdateSummary()
    {
        var count = _rows.Count;
        var size = RecordingTracker.FormatSize(_rows.Sum(r => r.File.Size));
        SummaryText.Text = count == 0 ? "Saved in " + _folder
            : $"{count} {(count == 1 ? "video" : "videos")}, {size}, in {_folder}";
        SummaryText.ToolTip = _folder;
        EmptyState.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        List.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
        FooterText.Visibility = count == 0 ? Visibility.Hidden : Visibility.Visible;
    }

    /// <summary>Asks Windows for each video's thumbnail on a background thread (it can take a moment per file).</summary>
    private void LoadThumbnails()
    {
        var todo = _rows.Where(r => r.Thumbnail == null && !r.IsLive && r.File.Length != null)
                        .Select(r => (Row: r, Key: (r.Path, LastWrite(r.Path)))).ToList();
        if (todo.Count == 0) return;
        var size = (int)Math.Ceiling(128 * VisualTreeHelper.GetDpi(this).DpiScaleX);
        var thread = new Thread(() =>
        {
            foreach (var (row, key) in todo)
            {
                var image = ShellThumbnail.Load(row.Path, size);
                if (image == null) continue;
                Dispatcher.BeginInvoke(() => { _thumbs[key] = image; row.Thumbnail = image; });
            }
        }) { IsBackground = true, Name = "Recording thumbnails" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private static DateTime LastWrite(string path)
    {
        try { return System.IO.File.GetLastWriteTimeUtc(path); } catch (Exception) { return default; }
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    // ================= Actions =================

    private RecordingRow? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as RecordingRow;

    private void Play_Click(object sender, RoutedEventArgs e) { if (RowOf(sender) is { } r) Play(r); }
    private void Show_Click(object sender, RoutedEventArgs e) { if (RowOf(sender) is { } r) MainWindow.ShowInExplorer(r.Path); }
    private void Rename_Click(object sender, RoutedEventArgs e) { if (RowOf(sender) is { } r) StartRename(r); }
    private void Delete_Click(object sender, RoutedEventArgs e) { if (RowOf(sender) is { } r) Delete(r); }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            ShowMessage("Can't open the folder: " + ex.Message, error: true);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void List_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindParent<Button>(d) != null) return;
        if (FindParent<ListBoxItem>(e.OriginalSource as DependencyObject)?.DataContext is RecordingRow r) Play(r);
    }

    private void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox || List.SelectedItem is not RecordingRow r) return;
        switch (e.Key)
        {
            case Key.Enter: Play(r); break;
            case Key.F2: StartRename(r); break;
            case Key.Delete: Delete(r); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Play(RecordingRow r)
    {
        if (r.IsLive) return;
        try { Process.Start(new ProcessStartInfo(r.Path) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            ShowMessage($"Can't play \"{r.Title}\": {ex.Message}", error: true);
        }
    }

    private void Delete(RecordingRow r)
    {
        if (r.IsLive) return;
        var index = _rows.IndexOf(r);
        try
        {
            FileSystem.DeleteFile(r.Path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowMessage($"Can't delete \"{r.Title}\". Close it in other apps and try again.", error: true);
            return;
        }
        _rows.Remove(r);
        List.Items.Refresh();
        UpdateSummary();
        if (_rows.Count > 0)
        {
            List.SelectedIndex = Math.Min(index, _rows.Count - 1);
            FocusSelected();
        }
        ShowMessage($"Moved \"{r.Title}\" to the Recycle Bin.");
    }

    // ================= Rename =================

    private void StartRename(RecordingRow r)
    {
        if (r.IsLive) return;
        foreach (var other in _rows) other.IsRenaming = false;
        List.SelectedItem = r;
        r.IsRenaming = true;
        ShowMessage("Type a new name, then press Enter. Esc cancels.");
    }

    private void RenameBox_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not TextBox box || !box.IsVisible) return;
        box.Text = (box.DataContext as RecordingRow)?.Title ?? "";
        Dispatcher.BeginInvoke(() => { box.Focus(); box.SelectAll(); }, DispatcherPriority.Input);
    }

    private void RenameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox { DataContext: RecordingRow r } box) return;
        if (e.Key == Key.Enter) { FinishRename(r, box.Text); e.Handled = true; }
        else if (e.Key == Key.Escape) { EndRename(r); e.Handled = true; }
    }

    private void RenameBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox { DataContext: RecordingRow { IsRenaming: true } r } box) FinishRename(r, box.Text);
    }

    private void EndRename(RecordingRow r)
    {
        r.IsRenaming = false;
        ShowHint();
        FocusSelected();
        Refresh();
    }

    private void FinishRename(RecordingRow r, string text)
    {
        if (!r.IsRenaming) return;
        var name = RecordingLibrary.CleanPart(text);
        if (name.Length == 0 || name == r.Title) { EndRename(r); return; }
        var dir = Path.GetDirectoryName(r.Path)!;
        var target = Path.Combine(dir, name + Path.GetExtension(r.Path));
        if (System.IO.File.Exists(target) && !SamePath(target, r.Path))
        {
            ShowMessage($"There's already a video called \"{name}\". Pick another name.", error: true);
            return;
        }
        try
        {
            System.IO.File.Move(r.Path, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            r.IsRenaming = false;
            FocusSelected();
            ShowMessage($"Can't rename it while it's open in another app.", error: true);
            return;
        }
        r.Update(r.File with { Path = target });
        r.IsRenaming = false;
        FocusSelected();
        ShowMessage($"Renamed to \"{name}\".");
        Refresh();
    }

    // ================= Footer and focus =================

    private void ShowHint() => ShowMessage("Double-click a video to play it. F2 renames it, Del moves it to the Recycle Bin.");

    private void ShowMessage(string text, bool error = false)
    {
        FooterText.Text = text;
        FooterText.Foreground = (Brush)FindResource(error ? "Danger" : "Muted");
    }

    private void FocusSelected()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (List.SelectedItem is { } item && List.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem c) c.Focus();
        }, DispatcherPriority.Background);
    }

    private static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null && d is not T) d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }

    // ================= Screenshot demo =================

    /// <summary>Fills the list with made-up recordings for the screenshot (no files on disk).</summary>
    internal void ShowDemo(bool empty)
    {
        _demo = true;
        _rows.Clear();
        if (!empty)
        {
            var now = DateTime.Now;
            var items = new (string Name, double HoursAgo, int Minutes, long Mb, Color A, Color B, bool Live)[]
            {
                ("PadCast_x", 0.2, 12, 1430, Color.FromRgb(0x2F, 0xB8, 0xFF), Color.FromRgb(0x5B, 0x5B, 0xFF), true),
                ("{0:yyyy-MM-dd HH-mm} iPad Air", 2.5, 48, 5210, Color.FromRgb(0x1E, 0x29, 0x3B), Color.FromRgb(0x4F, 0x46, 0xE5), false),
                ("Procreate timelapse", 26, 31, 3380, Color.FromRgb(0xF5, 0x9E, 0x0B), Color.FromRgb(0xDB, 0x27, 0x77), false),
                ("{0:yyyy-MM-dd HH-mm} iPad Air", 75, 7, 690, Color.FromRgb(0x10, 0xB9, 0x81), Color.FromRgb(0x06, 0x5F, 0x46), false),
                ("Math notes for Lena", 170, 22, 1810, Color.FromRgb(0xE5, 0xE7, 0xEB), Color.FromRgb(0x94, 0xA3, 0xB8), false),
            };
            foreach (var it in items)
            {
                var started = now.AddHours(-it.HoursAgo);
                var name = it.Live ? $"PadCast_{started:yyyy-MM-dd_HH-mm-ss}.1.H265.AAC" : string.Format(it.Name, started);
                var row = new RecordingRow(new RecordingFile(Path.Combine(_folder, name + ".mp4"), started, it.Mb << 20,
                                                             it.Live ? null : TimeSpan.FromMinutes(it.Minutes).Add(TimeSpan.FromSeconds(it.Mb % 60))))
                {
                    Thumbnail = DemoThumb(it.A, it.B),
                };
                if (it.Live) { row.IsLive = true; row.LiveLength = TimeSpan.FromMinutes(it.Minutes).Add(TimeSpan.FromSeconds(30)); }
                _rows.Add(row);
            }
        }
        List.Items.Refresh();
        UpdateSummary();
        if (_rows.Count > 1) List.SelectedIndex = 1;
    }

    /// <summary>A stand-in frame: a gradient "screen" with a few app-like shapes.</summary>
    private static ImageSource DemoThumb(Color a, Color b)
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(a, b, 35), null, new Rect(0, 0, 256, 144));
            var white = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
            var soft = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
            dc.DrawRoundedRectangle(soft, null, new Rect(14, 14, 62, 116), 8, 8);
            dc.DrawRoundedRectangle(white, null, new Rect(90, 18, 120, 12), 6, 6);
            dc.DrawRoundedRectangle(soft, null, new Rect(90, 42, 150, 88), 8, 8);
            dc.DrawRoundedRectangle(white, null, new Rect(22, 26, 46, 8), 4, 4);
            dc.DrawRoundedRectangle(white, null, new Rect(22, 42, 34, 8), 4, 4);
        }
        var bmp = new RenderTargetBitmap(256, 144, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(v);
        bmp.Freeze();
        return bmp;
    }

    private sealed class StringTupleComparer : IEqualityComparer<(string, DateTime)>
    {
        public static readonly StringTupleComparer Instance = new();
        public bool Equals((string, DateTime) x, (string, DateTime) y) =>
            string.Equals(x.Item1, y.Item1, StringComparison.OrdinalIgnoreCase) && x.Item2 == y.Item2;
        public int GetHashCode((string, DateTime) k) => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(k.Item1), k.Item2);
    }
}
