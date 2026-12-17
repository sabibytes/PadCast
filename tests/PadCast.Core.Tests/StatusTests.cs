using PadCast.Core;
using Xunit;

public class StatusTests
{
    [Fact]
    public void FullSession()
    {
        var s = new ReceiverStatus();
        var changes = 0;
        s.Changed += () => changes++;

        s.OnProcessStarted();
        Assert.Equal(ReceiverState.Starting, s.State);

        s.ProcessLine("Initialized server socket(s)");
        Assert.Equal(ReceiverState.Waiting, s.State);

        // A discovery probe connects and leaves without changing anything.
        s.ProcessLine("Accepted IPv4 client on socket 7, port 7000");
        s.ProcessLine("Connection closed on socket 7");
        Assert.Equal(ReceiverState.Waiting, s.State);

        s.ProcessLine("Accepted IPv4 client on socket 8, port 7000");
        s.ProcessLine("connection request from Max's iPad (iPad15,5) with deviceID = AA:BB:CC:DD:EE:FF");
        Assert.Equal(ReceiverState.Connected, s.State);
        Assert.Equal("Max's iPad", s.ClientName);
        Assert.Equal("iPad15,5", s.ClientModel);

        s.ProcessLine("h265 vps size 24");
        Assert.Equal(ReceiverState.Mirroring, s.State);
        Assert.Equal("HEVC", s.Codec);
        Assert.Contains("Max's iPad", s.Describe());

        s.ProcessLine("Connection closed on socket 8");
        s.ProcessLine("Removing connection for socket 8");
        Assert.Equal(ReceiverState.Waiting, s.State);
        Assert.Null(s.ClientName);

        s.OnProcessExited();
        Assert.Equal(ReceiverState.Stopped, s.State);
        Assert.Equal(6, changes);
    }

    [Fact]
    public void H264_And_LostConnection()
    {
        var s = new ReceiverStatus();
        s.OnProcessStarted();
        s.ProcessLine("Initialized server socket(s)");
        s.ProcessLine("raop_rtp_mirror: SPS+PPS header size = 30");
        Assert.Equal("H.264", s.Codec);
        Assert.True(s.ProcessLine("*** ERROR lost connection with client (network problem?)"));
        Assert.Equal(ReceiverState.Waiting, s.State);
    }

    [Fact]
    public void ErrorAndNormalLines()
    {
        var s = new ReceiverStatus();
        Assert.True(s.ProcessLine("*** ERROR: something broke"));
        Assert.False(s.ProcessLine("UxPlay 1.74: An Open-Source AirPlay mirroring and audio-streaming server."));
    }
}

public class RestartPolicyTests
{
    [Fact]
    public void RestartsAFewTimesThenGivesUp()
    {
        var p = new RestartPolicy();
        var t = new DateTime(2026, 12, 16, 20, 0, 0);
        Assert.True(p.TryRestart(t));
        Assert.True(p.TryRestart(t.AddSeconds(10)));
        Assert.True(p.TryRestart(t.AddSeconds(20)));
        Assert.False(p.TryRestart(t.AddSeconds(30)));
        // Once things have been fine for a while, it restarts again.
        Assert.True(p.TryRestart(t.AddMinutes(3)));
        p.Reset();
        Assert.True(p.TryRestart(t.AddMinutes(3)));
    }

    [Fact]
    public void AppVideoShowsAsPlayingAndEnds()
    {
        var s = new ReceiverStatus();
        s.OnProcessStarted();
        s.ProcessLine("Initialized server socket(s)");
        s.ProcessLine("Accepted IPv4 client on socket 8, port 7000");
        s.ProcessLine("connection request from Max's iPad (iPad15,5) with deviceID = AA:BB:CC:DD:EE:FF");
        s.ProcessLine("********************on_video_play: location = mlhls://localhost/master.m3u8*** start position 12.000000 ********************");
        Assert.Equal(ReceiverState.Mirroring, s.State);
        Assert.True(s.PlayingVideo);
        Assert.Null(s.Codec);
        Assert.StartsWith("Playing a video", s.Describe());

        s.ProcessLine("**************************on_video_stop");
        Assert.Equal(ReceiverState.Connected, s.State);
        Assert.False(s.PlayingVideo);

        // Switching to screen mirroring afterwards is ordinary mirroring again.
        s.ProcessLine("on_video_play: location = mlhls://localhost/master.m3u8");
        s.ProcessLine("h265 vps size 24");
        Assert.False(s.PlayingVideo);
        Assert.Equal("HEVC", s.Codec);
    }
}
