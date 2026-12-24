using System.Windows;
using PadCast.Core;
using PadCast.Services;

namespace PadCast;

public partial class MainWindow
{
    // ================= "Enjoying PadCast?" (shown once) =================

    private void ShowSupportCard()
    {
        SupportText.Text = $"You've mirrored {_settings.MirrorSessions} times with PadCast. It's free, and made in my " +
                           "spare time. If it's useful to you, a membership on the wh1zze YouTube channel helps keep it going.";
        SupportCard.Visibility = Visibility.Visible;
    }

    private void SupportOpen_Click(object sender, RoutedEventArgs e)
    {
        WhatsNew.OpenUrl(App.SupportUrl);
        SupportCard.Visibility = Visibility.Collapsed;
        ShowToast("Thank you for supporting PadCast!", success: true, notify: false);
    }

    private void SupportClose_Click(object sender, RoutedEventArgs e) => SupportCard.Visibility = Visibility.Collapsed;
}
