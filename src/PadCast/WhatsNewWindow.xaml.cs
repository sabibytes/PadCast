using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using PadCast.Interop;
using PadCast.Services;

namespace PadCast;

public partial class WhatsNewWindow : Window
{
    public WhatsNewWindow(string version, string markdown)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => Native.UseDarkTitleBar(new WindowInteropHelper(this).Handle);
        SubTitle.Text = $"PadCast {version}";
        // The header already names the version, so drop the note's own "# PadCast x.y.z" title.
        var lines = markdown.Replace("\r\n", "\n").Split('\n').ToList();
        var first = lines.FindIndex(l => l.Trim().Length > 0);
        if (first >= 0 && lines[first].StartsWith("# ", StringComparison.Ordinal)) lines.RemoveAt(first);
        Viewer.Document = WhatsNew.Render(string.Join("\n", lines), key => (Brush)FindResource(key));
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Support_Click(object sender, RoutedEventArgs e) => WhatsNew.OpenUrl(App.SupportUrl);
}
