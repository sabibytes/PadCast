using System.Buffers.Binary;
using PadCast.Core;
using Xunit;

namespace PadCast.Core.Tests;

public class RecordingLibraryTests
{
    private static readonly DateTime Start = new(2026, 12, 15, 18, 20, 4);

    [Fact]
    public void FriendlyNameHasDateTimeAndDevice()
    {
        Assert.Equal("2026-12-15 18-20 iPad Air.mp4", RecordingLibrary.FriendlyName(Start, "iPad Air"));
        Assert.Equal("2026-12-15 18-20.mp4", RecordingLibrary.FriendlyName(Start, null));
        Assert.Equal("2026-12-15 18-20 Max s iPad.mp4", RecordingLibrary.FriendlyName(Start, "Max:s/iPad..."));
    }

    [Fact]
    public void FreePathCountsUp()
    {
        var taken = new HashSet<string> { Path.Combine("v", "a.mp4"), Path.Combine("v", "a (2).mp4") };
        Assert.Equal(Path.Combine("v", "a (3).mp4"), RecordingLibrary.FreePath("v", "a.mp4", taken.Contains));
        Assert.Equal(Path.Combine("v", "b.mp4"), RecordingLibrary.FreePath("v", "b.mp4", taken.Contains));
    }

    [Theory]
    [InlineData("PadCast_2026-12-15_18-20-04.1.H265.AAC.mp4", true)]
    [InlineData("PadCast_2026-12-15_18-20-04.mp4", true)]
    [InlineData("2026-12-15 18-20 iPad Air.mp4", false)]
    [InlineData("My trip.mp4", false)]
    public void KnowsUxPlaysOwnNames(string name, bool raw) => Assert.Equal(raw, RecordingLibrary.IsRawName(name));

    [Fact]
    public void ReadsStartFromBothNames()
    {
        Assert.Equal(Start, RecordingLibrary.StartedFromName(Path.Combine("v", "PadCast_2026-12-15_18-20-04.2.H264.AAC.mp4")));
        Assert.Equal(new DateTime(2026, 12, 15, 18, 20, 0), RecordingLibrary.StartedFromName("2026-12-15 18-20 iPad Air (2).mp4"));
        Assert.Equal(new DateTime(2026, 12, 15, 18, 20, 0), RecordingLibrary.StartedFromName("2026-12-15 18-20.mp4"));
        Assert.Null(RecordingLibrary.StartedFromName("Holiday.mp4"));
    }

    private static byte[] Box(string type, params byte[][] content)
    {
        var body = content.SelectMany(b => b).ToArray();
        var box = new byte[8 + body.Length];
        BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
        for (var i = 0; i < 4; i++) box[4 + i] = (byte)type[i];
        body.CopyTo(box, 8);
        return box;
    }

    private static byte[] Mvhd(uint timescale, uint duration)
    {
        var b = new byte[100];
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(12), timescale);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(16), duration);
        return Box("mvhd", b);
    }

    [Fact]
    public void ReadsLengthFromMoovAtTheEnd()
    {
        var file = Box("ftyp", new byte[16]).Concat(Box("mdat", new byte[500]))
            .Concat(Box("moov", Mvhd(1000, 750_500), Box("trak", new byte[20]))).ToArray();
        Assert.Equal(TimeSpan.FromSeconds(750.5), RecordingLibrary.ReadLength(new MemoryStream(file)));
    }

    [Fact]
    public void NoLengthWhileStillWriting()
    {
        // UxPlay writes moov last: a file being recorded has only ftyp + a growing mdat.
        var file = Box("ftyp", new byte[16]).Concat(Box("mdat", new byte[500])[..300]).ToArray();
        Assert.Null(RecordingLibrary.ReadLength(new MemoryStream(file)));
        Assert.Null(RecordingLibrary.ReadLength(new MemoryStream([1, 2, 3])));
    }

    [Fact]
    public void ListsNewestFirstWithLengths()
    {
        var dir = Directory.CreateTempSubdirectory("padcast-rec").FullName;
        try
        {
            var mp4 = Box("ftyp", new byte[16]).Concat(Box("moov", Mvhd(600, 6000))).ToArray();
            File.WriteAllBytes(Path.Combine(dir, "PadCast_2026-12-14_10-00-00.1.H264.AAC.mp4"), mp4);
            File.WriteAllBytes(Path.Combine(dir, "2026-12-15 18-20 iPad Air.mp4"), mp4);
            File.WriteAllText(Path.Combine(dir, "notes.txt"), "x");
            var list = RecordingLibrary.List(dir);
            Assert.Equal(2, list.Count);
            Assert.Equal("2026-12-15 18-20 iPad Air", list[0].Title);
            Assert.Equal(TimeSpan.FromSeconds(10), list[1].Length);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void WhenSaysTodayAndYesterday()
    {
        var now = new DateTime(2026, 12, 17, 12, 0, 0);
        Assert.StartsWith("Today ", RecordingLibrary.When(now.AddHours(-1), now));
        Assert.StartsWith("Yesterday ", RecordingLibrary.When(now.AddDays(-1), now));
        Assert.DoesNotContain("2026", RecordingLibrary.When(now.AddDays(-20), now));
        Assert.Contains("2025", RecordingLibrary.When(now.AddYears(-1), now));
    }
}
