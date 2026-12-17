using System.Windows;
using PadCast.Core;

namespace PadCast;

public partial class MainWindow
{
    // ================= Draw on the picture =================

    private DrawOverlay? _draw;

    private void Draw_Click(object sender, RoutedEventArgs e)
    {
        MarkBadgeSeen(DrawBadge);
        ToggleDrawing();
    }

    private void ToggleDrawing()
    {
        if (_draw != null)
        {
            _draw.Finish();
            return;
        }
        if (_status.State != ReceiverState.Mirroring || !ActiveHost.HasLiveChild)
        {
            ShowToast(_status.State == ReceiverState.Mirroring
                ? "Drawing works when the video is shown in PadCast"
                : "You can draw once your iPad is mirroring", success: false);
            return;
        }
        StartDrawing(ActiveHost);
    }

    private void StartDrawing(FrameworkElement target)
    {
        _draw = new DrawOverlay(target, e => _hotkeys.HandleKeyDown(e));
        _draw.Finished += () => { _draw = null; UpdateDrawUi(); };
        _draw.Closed += (_, _) => { _draw = null; UpdateDrawUi(); };
        _draw.Show();
        UpdateDrawUi();
    }

    /// <summary>The video went away (disconnect, pop out or back in): drawing ends with it.</summary>
    private void StopDrawing() => _draw?.Finish();

    private void UpdateDrawUi()
    {
        if (_draw != null) DrawButton.Foreground = (System.Windows.Media.Brush)FindResource("AccentText");
        else DrawButton.ClearValue(ForegroundProperty);
    }
}
