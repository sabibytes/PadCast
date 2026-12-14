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
        Viewer.Document = WhatsNew.Render(markdown, key => (Brush)FindResource(key));
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Support_Click(object sender, RoutedEventArgs e) => WhatsNew.OpenUrl(App.SupportUrl);
}
