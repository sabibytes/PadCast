using System.Windows;
using System.Windows.Interop;
using PadCast.Interop;

namespace PadCast;

/// <summary>Shown by the new PadCast.exe while it replaces the old files (a few seconds).</summary>
public partial class UpdatingWindow : Window
{
    public UpdatingWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => Native.UseDarkTitleBar(new WindowInteropHelper(this).Handle);
    }
}
