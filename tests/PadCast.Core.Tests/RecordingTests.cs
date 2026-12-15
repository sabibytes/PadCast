using PadCast.Core;
using Xunit;

public class RecordingTests
{
    private static readonly DateTime T0 = new(2026, 12, 15, 12, 0, 0);

    [Fact]
    public void FollowsFilesAndReportsSavedOnes()
    {
        var r = new RecordingTracker();
        var saved = new List<string>();
        r.Saved += (path, _) => saved.Add(path);

        r.ProcessLine(@"Started recording to: C:\Videos\PadCast\PadCast_2026-12-15_12-00-00.1.H265.AAC.mp4", T0);
        Assert.Equal(@"C:\Videos\PadCast\PadCast_2026-12-15_12-00-00.1.H265.AAC.mp4", r.CurrentFile);
        Assert.Equal(T0, r.StartedAt);

        // Codec change: UxPlay goes straight to the next file.
        r.ProcessLine(@"Started recording to: C:\Videos\PadCast\PadCast_2026-12-15_12-00-00.2.H264.AAC.mp4", T0.AddMinutes(3));
        Assert.Single(saved);
        r.ProcessLine("Stopped recording", T0.AddMinutes(5));
        Assert.Equal(2, saved.Count);
        Assert.Null(r.CurrentFile);

        r.Finish(); // nothing open: no extra event
        Assert.Equal(2, saved.Count);
    }

    [Theory]
    [InlineData(900_000L, "878 KB")]
    [InlineData(50_331_648L, "48 MB")]
    [InlineData(1_288_490_189L, "1.2 GB")]
    public void Sizes(long bytes, string text) => Assert.Equal(text, RecordingTracker.FormatSize(bytes));

    [Fact]
    public void Durations()
    {
        Assert.Equal("0:42", RecordingTracker.FormatDuration(TimeSpan.FromSeconds(42)));
        Assert.Equal("12:05", RecordingTracker.FormatDuration(TimeSpan.FromSeconds(725)));
        Assert.Equal("1:02:09", RecordingTracker.FormatDuration(TimeSpan.FromSeconds(3729)));
    }
}
