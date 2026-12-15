using PadCast.Core;
using Xunit;

public class LiveControlTests
{
    [Fact]
    public void AccessFileListsDevices()
    {
        var s = new ReceiverSettings();
        DeviceAccess.Allow(s, new KnownDevice { Id = "4A:1F:9C:20:B3:7E", Name = "A" });
        DeviceAccess.Block(s, new KnownDevice { Id = "02:9E:44:A7:C0:15", Name = "B" });
        s.AllowedDevices.Add(new KnownDevice { Id = "bad id; rm", Name = "C" });
        Assert.Equal("restrict 1\nallow 4A:1F:9C:20:B3:7E\nblock 02:9E:44:A7:C0:15\n", LiveControl.AccessFile(s));
    }

    [Fact]
    public void AccessFileTurnsRestrictOff()
    {
        var s = new ReceiverSettings { AskBeforeNewDevices = false };
        Assert.StartsWith("restrict 0\n", LiveControl.AccessFile(s));
    }

    [Theory]
    [InlineData(VideoRotation.None, VideoFlip.None, "identity")]
    [InlineData(VideoRotation.Left, VideoFlip.None, "90l")]
    [InlineData(VideoRotation.Right, VideoFlip.None, "90r")]
    [InlineData(VideoRotation.None, VideoFlip.Both, "180")]
    [InlineData(VideoRotation.None, VideoFlip.Horizontal, "horiz")]
    [InlineData(VideoRotation.Left, VideoFlip.Horizontal, "ul-lr")]
    [InlineData(VideoRotation.Right, VideoFlip.Vertical, "ul-lr")]
    public void OrientationMatchesUxPlay(VideoRotation r, VideoFlip f, string method) =>
        Assert.Equal(method, LiveControl.Orientation(r, f));

    [Fact]
    public void LiveSettingsDontNeedRestart()
    {
        var a = new ReceiverSettings();
        var b = a.Clone();
        b.Rotation = VideoRotation.Left;
        b.Flip = VideoFlip.Both;
        b.AskBeforeNewDevices = false;
        DeviceAccess.Allow(b, new KnownDevice { Id = "4A:1F:9C:20:B3:7E", Name = "A" });
        Assert.Equal(LiveControl.WithoutLiveSettings(a).ToJson(), LiveControl.WithoutLiveSettings(b).ToJson());
        b.Quality = QualityPreset.Native;
        Assert.NotEqual(LiveControl.WithoutLiveSettings(a).ToJson(), LiveControl.WithoutLiveSettings(b).ToJson());
    }
}

public class MirroringDetectionTests
{
    private static ReceiverStatus Connected()
    {
        var s = new ReceiverStatus();
        s.OnProcessStarted();
        s.ProcessLine("Initialized server socket(s)");
        s.ProcessLine("connection request from Max's iPad (iPad15,5) with deviceID = 4A:1F:9C:20:B3:7E");
        return s;
    }

    [Fact]
    public void GeometryLineMeansMirroring()
    {
        var s = Connected();
        var sized = 0;
        s.VideoSizeChanged += () => sized++;
        s.ProcessLine("*** codec is h265: geometry is (w,h)=(2732,2048) (source); (x,y)=(0,0); (w,h)=(2732,2048)");
        Assert.Equal(ReceiverState.Mirroring, s.State);
        Assert.Equal("HEVC", s.Codec);
        Assert.Equal((2732, 2048), (s.VideoWidth, s.VideoHeight));
        Assert.Equal(1, sized);
    }

    [Fact]
    public void UsesTheShownSizeNotTheSource()
    {
        var s = Connected();
        s.ProcessLine("*** codec is h264: geometry is (w,h)=(1920,1080) (source); (x,y)=(0,0); (w,h)=(886,1920)");
        Assert.Equal("H.264", s.Codec);
        Assert.Equal((886, 1920), (s.VideoWidth, s.VideoHeight));
    }

    [Fact]
    public void BeginStreamingMeansMirroring()
    {
        var s = Connected();
        s.ProcessLine("Begin streaming to GStreamer video pipeline");
        Assert.Equal(ReceiverState.Mirroring, s.State);
    }

    [Fact]
    public void MarkerTurnsOnLiveControls()
    {
        var s = new ReceiverStatus();
        s.OnProcessStarted();
        Assert.False(s.LiveControls);
        s.ProcessLine(LiveControl.Marker);
        Assert.True(s.LiveControls);
        s.OnProcessExited();
        Assert.False(s.LiveControls);
    }

    [Fact]
    public void VolumeMarkerTurnsOnLiveVolume()
    {
        var s = new ReceiverStatus();
        s.OnProcessStarted();
        s.ProcessLine(LiveControl.Marker);
        Assert.False(s.LiveVolume); // 0.5.1's UxPlay: Windows mixer
        s.OnProcessStarted();
        s.ProcessLine("PadCast patch: live access, live orientation, live volume");
        Assert.True(s.LiveControls);
        Assert.True(s.LiveVolume);
    }

    [Fact]
    public void ControlFileCarriesVolumeAndMute()
    {
        var s = new ReceiverSettings { Volume = 37, Muted = true, Rotation = VideoRotation.Right };
        Assert.Equal("orientation 90r\nvolume 0.37\nmute 1\n", LiveControl.ControlFile(s));
        s.Volume = 100;
        s.Muted = false;
        Assert.Contains("volume 1.00\nmute 0\n", LiveControl.ControlFile(s));
    }
}
