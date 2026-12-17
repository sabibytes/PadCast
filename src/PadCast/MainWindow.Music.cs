using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Ellipse = System.Windows.Shapes.Ellipse;
using System.Windows.Threading;
using Microsoft.Win32;
using PadCast.Controls;
using PadCast.Core;
using PadCast.Interop;
using PadCast.Services;

namespace PadCast;

public partial class MainWindow
{
    // ================= Music mode =================

    /// <summary>Clears old song files and returns whether music mode is on for this start.</summary>
    private bool PrepareNowPlayingFiles()
    {
        ClearNowPlaying();
        if (!_settings.MusicMode || !_settings.AudioEnabled) return false;
        try
        {
            Directory.CreateDirectory(NowPlayingDir);
            File.Delete(CoverArtFile);
            File.Delete(MetadataFile);
            return true;
        }
        catch (Exception ex)
        {
            Log("! Music mode is off for this session: " + ex.Message);
            return false;
        }
    }

    private void PollNowPlaying()
    {
        if (_activeSettings is not { MusicMode: true }) return;
        try
        {
            var meta = new FileInfo(MetadataFile);
            if (meta.Exists && meta.LastWriteTimeUtc != _metaStamp && meta.LastWriteTimeUtc > _musicIgnoreBeforeUtc)
            {
                _metaStamp = meta.LastWriteTimeUtc;
                _nowPlaying = NowPlaying.Parse(ReadShared(MetadataFile) is { } bytes
                    ? System.Text.Encoding.UTF8.GetString(bytes) : null);
                UpdateNowPlayingUi();
            }
            var cover = new FileInfo(CoverArtFile);
            if (cover.Exists && cover.LastWriteTimeUtc != _coverStamp && cover.LastWriteTimeUtc > _musicIgnoreBeforeUtc)
            {
                _coverStamp = cover.LastWriteTimeUtc;
                var image = cover.Length > 0 ? LoadImage(ReadShared(CoverArtFile)) : null;
                NowPlayingCover.Source = NowPlayingSmallCover.Source = image;
            }
        }
        catch (IOException)
        {
            // UxPlay is writing the file right now; try again next second.
        }
    }

    private static byte[]? ReadShared(string path)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var ms = new MemoryStream();
        f.CopyTo(ms);
        return ms.ToArray();
    }

    private static BitmapImage? LoadImage(byte[]? bytes)
    {
        if (bytes == null || bytes.Length < 100) return null; // UxPlay writes a 1-pixel placeholder at first
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = new MemoryStream(bytes);
            image.DecodePixelWidth = 560;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void ClearNowPlaying()
    {
        _musicIgnoreBeforeUtc = DateTime.UtcNow;
        _nowPlaying = new NowPlaying(null, null, null);
        NowPlayingCover.Source = NowPlayingSmallCover.Source = null;
        UpdateNowPlayingUi();
    }

    private void UpdateNowPlayingUi()
    {
        var np = _nowPlaying;
        NowPlayingTitle.Text = MusicTitle.Text = np.Title ?? "Unknown title";
        var by = string.Join(", ", new[] { np.Artist, np.Album }.Where(x => !string.IsNullOrEmpty(x)));
        NowPlayingArtist.Text = MusicArtist.Text = by;
        UpdateStatusUi();
    }
}
